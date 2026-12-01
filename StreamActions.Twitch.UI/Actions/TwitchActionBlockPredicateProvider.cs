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
using StreamActions.Abstractions.Actions;
using StreamActions.Common.Exceptions;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Ads;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Channels;
using StreamActions.Twitch.Api.Charity;
using StreamActions.Twitch.Api.Chat;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Goals;
using StreamActions.Twitch.Api.GuestStar;
using StreamActions.Twitch.Api.HypeTrain;
using StreamActions.Twitch.Api.Moderation.Objects;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.Api.Schedule.Objects;
using StreamActions.Twitch.Api.Streams;
using StreamActions.Twitch.Api.Subscriptions;
using StreamActions.Twitch.Api.Users;
using StreamActions.Twitch.Exceptions;
using StreamActions.Twitch.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Provides the memoized Twitch Helix read-state predicates for Action Block profile conditions, <see cref="IfActionBlock"/> branches, and inline step conditions.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="TwitchActionBlockPredicateProvider"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider for uptime and schedule vacation calculations.</param>
public sealed class TwitchActionBlockPredicateProvider(TimeProvider? timeProvider = null) : IActionBlockPredicateProvider
{
    #region Private Constants

    /// <summary>
    /// Allowed subscription tier values exposed for <c>Twitch.User.SubscriptionTier</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _subscriptionTierValues = ["1000", "2000", "3000"];

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Ordered catalog of all Twitch read-state predicate descriptors.
    /// </summary>
    private static readonly IReadOnlyList<ActionBlockPredicateDescriptor> _descriptors = CreateDescriptors();

    /// <summary>
    /// Lookup table of predicate descriptors keyed case-insensitively by predicate key.
    /// </summary>
    private static readonly Dictionary<string, ActionBlockPredicateDescriptor> _descriptorsByKey =
        _descriptors.ToDictionary(static d => d.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional <see cref="System.TimeProvider"/> override used for stream uptime and schedule vacation checks.
    /// </summary>
    private readonly TimeProvider? _timeProvider = timeProvider;

    #endregion Private Fields
    #region Public Constructors

    #endregion Public Constructors

    #region Public Methods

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
        string baseKey = trimmed;
        string? keyArg = null;

        int colonIndex = trimmed.IndexOf(':', StringComparison.Ordinal);
        if (colonIndex >= 0)
        {
            baseKey = trimmed[..colonIndex].Trim();
            keyArg = trimmed[(colonIndex + 1)..].Trim();
        }

        if (!_descriptorsByKey.TryGetValue(baseKey, out ActionBlockPredicateDescriptor? descriptor))
        {
            return ActionBlockPredicateResolution.NotHandled;
        }

        if (colonIndex >= 0 && !descriptor.SupportsKeyArgument)
        {
            return ActionBlockPredicateResolution.NotHandled;
        }

        string canonicalKey = descriptor.Key;
        return canonicalKey.StartsWith("Twitch.Stream.", StringComparison.Ordinal)
            ? await this.ResolveStreamPredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.Channel.", StringComparison.Ordinal)
            ? await ResolveChannelPredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.Chat.", StringComparison.Ordinal)
            ? await ResolveChatPredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.Moderation.", StringComparison.Ordinal)
            ? await ResolveModerationPredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.User.", StringComparison.Ordinal)
            ? await ResolveUserPredicateAsync(canonicalKey, keyArg, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.Poll.", StringComparison.Ordinal)
                || canonicalKey.StartsWith("Twitch.Prediction.", StringComparison.Ordinal)
            ? await ResolvePollOrPredictionPredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.Ads.", StringComparison.Ordinal)
            ? await ResolveAdsPredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false)
            : canonicalKey.StartsWith("Twitch.ChannelPoints.", StringComparison.Ordinal)
            ? await ResolveChannelPointsPredicateAsync(canonicalKey, keyArg, context, cancellationToken).ConfigureAwait(false)
            : await this.ResolveEngagementOrSchedulePredicateAsync(canonicalKey, context, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Domain Resolvers

    /// <summary>
    /// Resolves <c>Twitch.Stream.*</c> predicates via memoized <see cref="TwitchStream.GetStreams"/>.
    /// </summary>
    private async ValueTask<ActionBlockPredicateResolution> ResolveStreamPredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        string cacheKey = $"twitch:pred:stream:{context.WorkspaceId}";
        CachedOutcome<TwitchStream> outcome = await GetOrFetchAsync(
            context,
            cacheKey,
            static async (lease, broadcasterId, _) =>
            {
                if (!string.IsNullOrWhiteSpace(broadcasterId))
                {
                    ResponseData<TwitchStream>? response = await TwitchStream
                        .GetStreams(lease.TwitchSession, userIds: [broadcasterId])
                        .ConfigureAwait(false);
                    return FromFirstResponse(response);
                }

                string login = CleanHandle(lease.BroadcasterLogin);
                if (string.IsNullOrEmpty(login))
                {
                    return CachedOutcome<TwitchStream>.Failed;
                }

                ResponseData<TwitchStream>? loginResponse = await TwitchStream
                    .GetStreams(lease.TwitchSession, userLogins: [login])
                    .ConfigureAwait(false);
                return FromFirstResponse(loginResponse);
            },
            requireBroadcasterId: false,
            cancellationToken).ConfigureAwait(false);

        if (!outcome.Succeeded)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        TwitchStream? stream = outcome.Value;
        if (string.Equals(key, "Twitch.Stream.IsLive", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(FormatBool(stream is not null));
        }

        if (stream is null)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        if (string.Equals(key, "Twitch.Stream.Title", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(stream.Title);
        }

        if (string.Equals(key, "Twitch.Stream.Game", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(stream.GameName);
        }

        if (string.Equals(key, "Twitch.Stream.GameId", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(stream.GameId);
        }

        if (string.Equals(key, "Twitch.Stream.ViewerCount", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(FormatInt(stream.ViewerCount));
        }

        if (string.Equals(key, "Twitch.Stream.Language", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(stream.Language);
        }

        if (string.Equals(key, "Twitch.Stream.Tags", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(FormatTags(stream.Tags));
        }

        if (string.Equals(key, "Twitch.Stream.IsMature", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.Found(FormatNullableBool(stream.IsMature));
        }

        if (string.Equals(key, "Twitch.Stream.UptimeMinutes", StringComparison.Ordinal))
        {
            if (!stream.StartedAt.HasValue)
            {
                return ActionBlockPredicateResolution.Found(null);
            }

            TimeProvider timeProvider = this.ResolveTimeProvider(context);
            DateTimeOffset startedAtUtc = ToUtcDateTimeOffset(stream.StartedAt.Value);
            int uptimeMinutes = (int)Math.Max(0, (timeProvider.GetUtcNow() - startedAtUtc).TotalMinutes);
            return ActionBlockPredicateResolution.Found(uptimeMinutes.ToString(CultureInfo.InvariantCulture));
        }

        return ActionBlockPredicateResolution.NotHandled;
    }

    /// <summary>
    /// Resolves <c>Twitch.Channel.*</c> predicates via memoized channel, follower, and subscriber endpoints.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolveChannelPredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        if (string.Equals(key, "Twitch.Channel.FollowerCount", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<ChannelFollower>> followers = await GetOrFetchAsync(
                context,
                $"twitch:pred:followers:total:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromResponse(
                    await ChannelFollower.GetChannelFollowers(lease.TwitchSession, broadcasterId, userId: null, first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(followers.Succeeded ? FormatInt(followers.Value?.Total) : null);
        }

        if (string.Equals(key, "Twitch.Channel.SubscriberCount", StringComparison.Ordinal))
        {
            CachedOutcome<SubscriptionResponse> subs = await GetOrFetchAsync(
                context,
                $"twitch:pred:subs:total:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromResponse(
                    await Subscription.GetBroadcasterSubscriptions(lease.TwitchSession, broadcasterId, first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(subs.Succeeded ? FormatInt(subs.Value?.Total) : null);
        }

        CachedOutcome<Channel> channelOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:channel:{context.WorkspaceId}",
            static async (lease, broadcasterId, _) => FromFirstResponse(
                await Channel.GetChannelInformation(lease.TwitchSession, [broadcasterId]).ConfigureAwait(false)),
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        if (!channelOutcome.Succeeded || channelOutcome.Value is null)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        Channel channel = channelOutcome.Value;
        return key switch
        {
            "Twitch.Channel.Title" => ActionBlockPredicateResolution.Found(channel.Title),
            "Twitch.Channel.Game" => ActionBlockPredicateResolution.Found(channel.GameName),
            "Twitch.Channel.GameId" => ActionBlockPredicateResolution.Found(channel.GameId),
            "Twitch.Channel.Language" => ActionBlockPredicateResolution.Found(channel.BroadcasterLanguage),
            "Twitch.Channel.Delay" => ActionBlockPredicateResolution.Found(FormatInt(channel.Delay)),
            "Twitch.Channel.Tags" => ActionBlockPredicateResolution.Found(FormatTags(channel.Tags)),
            "Twitch.Channel.IsBrandedContent" => ActionBlockPredicateResolution.Found(FormatNullableBool(channel.IsBrandedContent)),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    /// <summary>
    /// Resolves <c>Twitch.Chat.*</c> predicates via memoized chat settings, pinned messages, and shared chat session endpoints.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolveChatPredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        if (string.Equals(key, "Twitch.Chat.SharedChatActive", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<SharedChatSession>> shared = await GetOrFetchAsync(
                context,
                $"twitch:pred:chat:shared:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromResponse(
                    await SharedChatSession.GetSharedChatSession(lease.TwitchSession, broadcasterId).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(
                shared.Succeeded ? FormatBool(shared.Value?.Data is { Count: > 0 }) : null);
        }

        if (string.Equals(key, "Twitch.Chat.HasPinnedMessage", StringComparison.Ordinal)
            || string.Equals(key, "Twitch.Chat.PinnedMessageCount", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<PinnedChatMessage>> pinned = await GetOrFetchAsync(
                context,
                $"twitch:pred:chat:pinned:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromResponse(
                    await PinnedChatMessage
                        .GetPinnedChatMessages(lease.TwitchSession, broadcasterId, ResolveModeratorId(lease, broadcasterId))
                        .ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            if (!pinned.Succeeded)
            {
                return ActionBlockPredicateResolution.Found(null);
            }

            int count = pinned.Value?.Data?.Count ?? 0;
            return string.Equals(key, "Twitch.Chat.HasPinnedMessage", StringComparison.Ordinal)
                ? ActionBlockPredicateResolution.Found(FormatBool(count > 0))
                : ActionBlockPredicateResolution.Found(count.ToString(CultureInfo.InvariantCulture));
        }

        CachedOutcome<ChatSettings> settingsOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:chat:settings:{context.WorkspaceId}",
            static async (lease, broadcasterId, _) => FromFirstResponse(
                await ChatSettings
                    .GetChatSettings(lease.TwitchSession, broadcasterId, ResolveModeratorId(lease, broadcasterId))
                    .ConfigureAwait(false)),
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        if (!settingsOutcome.Succeeded || settingsOutcome.Value is null)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        ChatSettings settings = settingsOutcome.Value;
        return key switch
        {
            "Twitch.Chat.SlowMode" => ActionBlockPredicateResolution.Found(FormatNullableBool(settings.SlowMode)),
            "Twitch.Chat.SlowModeWaitTime" => ActionBlockPredicateResolution.Found(FormatInt(settings.SlowModeWaitTime)),
            "Twitch.Chat.FollowerMode" => ActionBlockPredicateResolution.Found(FormatNullableBool(settings.FollowerMode)),
            "Twitch.Chat.FollowerModeDuration" => ActionBlockPredicateResolution.Found(FormatInt(settings.FollowerModeDuration)),
            "Twitch.Chat.SubscriberMode" => ActionBlockPredicateResolution.Found(FormatNullableBool(settings.SubscriberMode)),
            "Twitch.Chat.EmoteMode" => ActionBlockPredicateResolution.Found(FormatNullableBool(settings.EmoteMode)),
            "Twitch.Chat.UniqueChatMode" => ActionBlockPredicateResolution.Found(FormatNullableBool(settings.UniqueChatMode)),
            "Twitch.Chat.NonModeratorChatDelay" => ActionBlockPredicateResolution.Found(FormatNullableBool(settings.NonModeratorChatDelay)),
            "Twitch.Chat.NonModeratorChatDelayDuration" => ActionBlockPredicateResolution.Found(FormatInt(settings.NonModeratorChatDelayDuration)),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    /// <summary>
    /// Resolves <c>Twitch.Moderation.*</c> predicates via memoized Shield Mode lookup.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolveModerationPredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(key, "Twitch.Moderation.ShieldModeActive", StringComparison.Ordinal))
        {
            return ActionBlockPredicateResolution.NotHandled;
        }

        CachedOutcome<ShieldMode> shield = await GetOrFetchAsync(
            context,
            $"twitch:pred:moderation:shield:{context.WorkspaceId}",
            static async (lease, broadcasterId, _) => FromFirstResponse(
                await ShieldMode
                    .GetShieldModeStatus(lease.TwitchSession, broadcasterId, ResolveModeratorId(lease, broadcasterId))
                    .ConfigureAwait(false)),
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        return ActionBlockPredicateResolution.Found(
            shield.Succeeded ? FormatNullableBool(shield.Value?.IsActive) : null);
    }

    /// <summary>
    /// Resolves <c>Twitch.User.*</c> predicates for either the explicit <paramref name="keyArg"/> or the actor identity.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolveUserPredicateAsync(
        string key,
        string? keyArg,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        string? rawTarget = !string.IsNullOrWhiteSpace(keyArg)
            ? keyArg
            : !string.IsNullOrWhiteSpace(context.ActorIdentity?.PlatformUserId)
                ? context.ActorIdentity.PlatformUserId.Trim()
                : !string.IsNullOrWhiteSpace(context.ActorIdentity?.Username)
                    ? context.ActorIdentity.Username.Trim()
                    : null;

        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        string? targetUserId = await ResolveTargetUserIdAsync(context, rawTarget, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(targetUserId))
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        if (string.Equals(key, "Twitch.User.IsVip", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<VIP>> vipOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:user:vip:{context.WorkspaceId}:{targetUserId}",
                async (lease, broadcasterId, _) => FromResponse(
                    await VIP.GetVIPs(lease.TwitchSession, broadcasterId, userId: [targetUserId], first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(
                vipOutcome.Succeeded ? FormatBool(vipOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        if (string.Equals(key, "Twitch.User.IsModerator", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<Moderator>> modOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:user:mod:{context.WorkspaceId}:{targetUserId}",
                async (lease, broadcasterId, _) => FromResponse(
                    await Moderator.GetModerators(lease.TwitchSession, broadcasterId, userId: [targetUserId], first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(
                modOutcome.Succeeded ? FormatBool(modOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        if (string.Equals(key, "Twitch.User.IsBanned", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<BannedUser>> banOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:user:banned:{context.WorkspaceId}:{targetUserId}",
                async (lease, broadcasterId, _) => FromResponse(
                    await BannedUser.GetBannedUsers(lease.TwitchSession, broadcasterId, userIds: [targetUserId], first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(
                banOutcome.Succeeded ? FormatBool(banOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        if (string.Equals(key, "Twitch.User.IsFollower", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<ChannelFollower>> followOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:user:follower:{context.WorkspaceId}:{targetUserId}",
                async (lease, broadcasterId, _) => FromResponse(
                    await ChannelFollower.GetChannelFollowers(lease.TwitchSession, broadcasterId, userId: targetUserId, first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);
            return ActionBlockPredicateResolution.Found(
                followOutcome.Succeeded ? FormatBool(followOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        CachedOutcome<Subscription> subOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:user:sub:{context.WorkspaceId}:{targetUserId}",
            async (lease, broadcasterId, _) =>
            {
                SubscriptionResponse? response = await Subscription
                    .CheckUserSubscription(lease.TwitchSession, broadcasterId, targetUserId)
                    .ConfigureAwait(false);
                if (response is null)
                {
                    return CachedOutcome<Subscription>.Failed;
                }

                if (response.Status == HttpStatusCode.NotFound)
                {
                    return new CachedOutcome<Subscription>(Succeeded: true, Value: null);
                }

                if (!response.IsSuccessStatusCode)
                {
                    return CachedOutcome<Subscription>.Failed;
                }

                Subscription? sub = response.Data is { Count: > 0 } ? response.Data[0] : null;
                return new CachedOutcome<Subscription>(Succeeded: true, Value: sub);
            },
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        if (!subOutcome.Succeeded)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        Subscription? subscription = subOutcome.Value;
        return key switch
        {
            "Twitch.User.IsSubscriber" => ActionBlockPredicateResolution.Found(FormatBool(subscription is not null)),
            "Twitch.User.SubscriptionTier" => ActionBlockPredicateResolution.Found(
                subscription?.Tier is Subscription.SubscriptionTier tier && tier != Subscription.SubscriptionTier.None
                    ? ((int)tier).ToString(CultureInfo.InvariantCulture)
                    : null),
            "Twitch.User.IsGiftSubscription" => ActionBlockPredicateResolution.Found(FormatNullableBool(subscription?.IsGift)),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    /// <summary>
    /// Resolves <c>Twitch.Poll.*</c> and <c>Twitch.Prediction.*</c> predicates.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolvePollOrPredictionPredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        if (key.StartsWith("Twitch.Poll.", StringComparison.Ordinal))
        {
            CachedOutcome<Poll> pollOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:poll:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromFirstResponse(
                    await Poll.GetPolls(lease.TwitchSession, broadcasterId, first: 1).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            if (!pollOutcome.Succeeded)
            {
                return ActionBlockPredicateResolution.Found(null);
            }

            Poll? poll = pollOutcome.Value;
            return key switch
            {
                "Twitch.Poll.IsActive" => ActionBlockPredicateResolution.Found(FormatBool(poll?.Status == Poll.PollStatus.Active)),
                "Twitch.Poll.Title" => ActionBlockPredicateResolution.Found(poll?.Title),
                _ => ActionBlockPredicateResolution.NotHandled,
            };
        }

        CachedOutcome<Prediction> predictionOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:prediction:{context.WorkspaceId}",
            static async (lease, broadcasterId, _) => FromFirstResponse(
                await Prediction.GetPredictions(lease.TwitchSession, broadcasterId, first: 1).ConfigureAwait(false)),
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        if (!predictionOutcome.Succeeded)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        Prediction? prediction = predictionOutcome.Value;
        return key switch
        {
            "Twitch.Prediction.IsActive" => ActionBlockPredicateResolution.Found(FormatBool(prediction?.Status == Prediction.PredictionStatus.Active)),
            "Twitch.Prediction.Status" => ActionBlockPredicateResolution.Found(prediction?.Status?.ToString()),
            "Twitch.Prediction.Title" => ActionBlockPredicateResolution.Found(prediction?.Title),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    /// <summary>
    /// Resolves <c>Twitch.Ads.*</c> predicates via memoized <see cref="AdSchedule.GetAdSchedule"/>.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolveAdsPredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        CachedOutcome<AdSchedule> adOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:ads:{context.WorkspaceId}",
            static async (lease, broadcasterId, _) => FromFirstResponse(
                await AdSchedule.GetAdSchedule(lease.TwitchSession, broadcasterId).ConfigureAwait(false)),
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        if (!adOutcome.Succeeded || adOutcome.Value is null)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        AdSchedule ad = adOutcome.Value;
        return key switch
        {
            "Twitch.Ads.SnoozeCount" => ActionBlockPredicateResolution.Found(FormatInt(ad.SnoozeCount)),
            "Twitch.Ads.PrerollFreeTimeSeconds" => ActionBlockPredicateResolution.Found(FormatInt(ad.PrerollFreeTimeSeconds)),
            "Twitch.Ads.NextAdAt" => ActionBlockPredicateResolution.Found(
                ad.NextAdAt.HasValue
                    ? ToUtcDateTimeOffset(ad.NextAdAt.Value).ToString("O", CultureInfo.InvariantCulture)
                    : null),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    /// <summary>
    /// Resolves <c>Twitch.ChannelPoints.*</c> predicates for the reward identified by <paramref name="keyArg"/> or <c>rewardId</c> payload.
    /// </summary>
    private static async ValueTask<ActionBlockPredicateResolution> ResolveChannelPointsPredicateAsync(
        string key,
        string? keyArg,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        string? rawRewardId = !string.IsNullOrWhiteSpace(keyArg)
            ? keyArg
            : context.Payload.TryGetValue("rewardId", out string? payloadRewardId) && !string.IsNullOrWhiteSpace(payloadRewardId)
                ? payloadRewardId.Trim()
                : context.Variables.TryGetValue("rewardId", out string? varRewardId) && !string.IsNullOrWhiteSpace(varRewardId)
                    ? varRewardId.Trim()
                    : null;

        if (!Guid.TryParse(rawRewardId, out Guid rewardId) || rewardId == Guid.Empty)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        CachedOutcome<ChannelPointsReward> rewardOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:reward:{context.WorkspaceId}:{rewardId:D}",
            async (lease, broadcasterId, _) => FromFirstResponse(
                await ChannelPointsReward.GetCustomReward(lease.TwitchSession, broadcasterId, id: [rewardId]).ConfigureAwait(false)),
            requireBroadcasterId: true,
            cancellationToken).ConfigureAwait(false);

        if (!rewardOutcome.Succeeded || rewardOutcome.Value is null)
        {
            return ActionBlockPredicateResolution.Found(null);
        }

        ChannelPointsReward reward = rewardOutcome.Value;
        return key switch
        {
            "Twitch.ChannelPoints.RewardIsEnabled" => ActionBlockPredicateResolution.Found(FormatNullableBool(reward.IsEnabled)),
            "Twitch.ChannelPoints.RewardIsPaused" => ActionBlockPredicateResolution.Found(FormatNullableBool(reward.IsPaused)),
            "Twitch.ChannelPoints.RewardIsInStock" => ActionBlockPredicateResolution.Found(FormatNullableBool(reward.IsInStock)),
            "Twitch.ChannelPoints.RewardCost" => ActionBlockPredicateResolution.Found(FormatInt(reward.Cost)),
            _ => ActionBlockPredicateResolution.NotHandled,
        };
    }

    /// <summary>
    /// Resolves <c>Twitch.HypeTrain.*</c>, <c>Twitch.Goals.*</c>, <c>Twitch.Charity.*</c>, <c>Twitch.Schedule.*</c>, and <c>Twitch.GuestStar.*</c> predicates.
    /// </summary>
    private async ValueTask<ActionBlockPredicateResolution> ResolveEngagementOrSchedulePredicateAsync(
        string key,
        ActionBlockPredicateContext context,
        CancellationToken cancellationToken)
    {
        if (key.StartsWith("Twitch.HypeTrain.", StringComparison.Ordinal))
        {
            CachedOutcome<HypeTrainStatus> hypeOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:hypetrain:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromFirstResponse(
                    await HypeTrainStatus.GetHypeTrainStatus(lease.TwitchSession, broadcasterId).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            if (!hypeOutcome.Succeeded)
            {
                return ActionBlockPredicateResolution.Found(null);
            }

            HypeTrain? current = hypeOutcome.Value?.Current;
            return key switch
            {
                "Twitch.HypeTrain.IsActive" => ActionBlockPredicateResolution.Found(FormatBool(current is not null)),
                "Twitch.HypeTrain.Level" => ActionBlockPredicateResolution.Found(FormatInt(current?.Level)),
                _ => ActionBlockPredicateResolution.NotHandled,
            };
        }

        if (string.Equals(key, "Twitch.Goals.HasActiveGoal", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<Goal>> goalOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:goals:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromResponse(
                    await Goal.GetCreatorGoals(lease.TwitchSession, broadcasterId).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            return ActionBlockPredicateResolution.Found(
                goalOutcome.Succeeded ? FormatBool(goalOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        if (string.Equals(key, "Twitch.Charity.HasActiveCampaign", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<CharityCampaign>> charityOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:charity:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) => FromResponse(
                    await CharityCampaign.GetCharityCampaigns(lease.TwitchSession, broadcasterId).ConfigureAwait(false)),
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            return ActionBlockPredicateResolution.Found(
                charityOutcome.Succeeded ? FormatBool(charityOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        if (string.Equals(key, "Twitch.Schedule.IsOnVacation", StringComparison.Ordinal))
        {
            CachedOutcome<ChannelSchedule> scheduleOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:schedule:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) =>
                {
                    ResponseDataObject<ChannelSchedule>? response = await ChannelSchedule
                        .GetChannelStreamSchedule(lease.TwitchSession, broadcasterId, first: 1)
                        .ConfigureAwait(false);
                    return response is null
                        ? CachedOutcome<ChannelSchedule>.Failed
                        : response.Status == HttpStatusCode.NotFound
                        ? new CachedOutcome<ChannelSchedule>(Succeeded: true, Value: null)
                        : !response.IsSuccessStatusCode
                        ? CachedOutcome<ChannelSchedule>.Failed
                        : new CachedOutcome<ChannelSchedule>(Succeeded: true, Value: response.Data);
                },
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            if (!scheduleOutcome.Succeeded)
            {
                return ActionBlockPredicateResolution.Found(null);
            }

            ScheduleVacation? vacation = scheduleOutcome.Value?.Vacation;
            if (vacation is null || !vacation.StartTime.HasValue || !vacation.EndTime.HasValue)
            {
                return ActionBlockPredicateResolution.Found(FormatBool(false));
            }

            DateTimeOffset now = this.ResolveTimeProvider(context).GetUtcNow();
            DateTimeOffset start = ToUtcDateTimeOffset(vacation.StartTime.Value);
            DateTimeOffset end = ToUtcDateTimeOffset(vacation.EndTime.Value);
            return ActionBlockPredicateResolution.Found(FormatBool(now >= start && now <= end));
        }

        if (string.Equals(key, "Twitch.GuestStar.IsSessionActive", StringComparison.Ordinal))
        {
            CachedOutcome<ResponseData<GuestStarSession>> guestStarOutcome = await GetOrFetchAsync(
                context,
                $"twitch:pred:gueststar:{context.WorkspaceId}",
                static async (lease, broadcasterId, _) =>
                {
                    ResponseData<GuestStarSession>? response = await GuestStarSession
                        .GetGuestStarSession(lease.TwitchSession, broadcasterId, ResolveModeratorId(lease, broadcasterId))
                        .ConfigureAwait(false);
                    return response is null
                        ? CachedOutcome<ResponseData<GuestStarSession>>.Failed
                        : response.Status == HttpStatusCode.NotFound
                        ? new CachedOutcome<ResponseData<GuestStarSession>>(Succeeded: true, Value: null)
                        : !response.IsSuccessStatusCode
                        ? CachedOutcome<ResponseData<GuestStarSession>>.Failed
                        : new CachedOutcome<ResponseData<GuestStarSession>>(Succeeded: true, Value: response);
                },
                requireBroadcasterId: true,
                cancellationToken).ConfigureAwait(false);

            return ActionBlockPredicateResolution.Found(
                guestStarOutcome.Succeeded ? FormatBool(guestStarOutcome.Value?.Data is { Count: > 0 }) : null);
        }

        return ActionBlockPredicateResolution.NotHandled;
    }

    #endregion Private Domain Resolvers

    #region Private Memoization And Formatting Helpers

    /// <summary>
    /// Resolves a numeric Twitch user ID from either a numeric ID string or a Twitch login name (memoized per evaluation).
    /// </summary>
    private static async ValueTask<string?> ResolveTargetUserIdAsync(
        ActionBlockPredicateContext context,
        string rawTarget,
        CancellationToken cancellationToken)
    {
        string trimmed = rawTarget.Trim();
        if (trimmed.All(char.IsAsciiDigit))
        {
            return trimmed;
        }

        string cleanedLogin = CleanHandle(trimmed);
        if (string.IsNullOrEmpty(cleanedLogin))
        {
            return null;
        }

        CachedOutcome<User> userOutcome = await GetOrFetchAsync(
            context,
            $"twitch:pred:user:login:{cleanedLogin}",
            async (lease, _, _) => FromFirstResponse(
                await User.GetUsers(lease.TwitchSession, logins: [cleanedLogin]).ConfigureAwait(false)),
            requireBroadcasterId: false,
            cancellationToken).ConfigureAwait(false);

        return userOutcome.Succeeded ? userOutcome.Value?.Id : null;
    }

    /// <summary>
    /// Executes <paramref name="fetchAsync"/> on cache miss using a workspace <see cref="TwitchWorkspaceSessionLease"/> disposed via <see langword="await using"/>, storing the outcome in <see cref="ActionBlockPredicateContext.EvaluationCache"/>.
    /// </summary>
    private static async ValueTask<CachedOutcome<T>> GetOrFetchAsync<T>(
        ActionBlockPredicateContext context,
        string cacheKey,
        Func<TwitchWorkspaceSessionLease, string, CancellationToken, Task<CachedOutcome<T>>> fetchAsync,
        bool requireBroadcasterId,
        CancellationToken cancellationToken)
        where T : class
    {
        if (context.EvaluationCache.TryGetValue(cacheKey, out object? existing)
            && existing is CachedOutcome<T> cached)
        {
            return cached;
        }

        ITwitchWorkspaceSessionProvider? sessionProvider = context.ServiceProvider?.GetService<ITwitchWorkspaceSessionProvider>();
        if (sessionProvider is null)
        {
            CachedOutcome<T> missingProvider = CachedOutcome<T>.Failed;
            context.EvaluationCache[cacheKey] = missingProvider;
            return missingProvider;
        }

        TwitchWorkspaceSessionLease? lease = await sessionProvider
            .GetSessionAsync(context.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        if (lease is null)
        {
            CachedOutcome<T> missingLease = CachedOutcome<T>.Failed;
            context.EvaluationCache[cacheKey] = missingLease;
            return missingLease;
        }

        CachedOutcome<T> outcome;
        await using (lease.ConfigureAwait(false))
        {
            string broadcasterId = ResolveBroadcasterId(lease);
            if (requireBroadcasterId && string.IsNullOrWhiteSpace(broadcasterId))
            {
                outcome = CachedOutcome<T>.Failed;
            }
            else
            {
                try
                {
                    outcome = await fetchAsync(lease, broadcasterId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsRecoverableTwitchException(ex, cancellationToken))
                {
                    outcome = CachedOutcome<T>.Failed;
                }
            }
        }

        context.EvaluationCache[cacheKey] = outcome;
        return outcome;
    }

    /// <summary>
    /// Wraps the first item of a <see cref="ResponseData{T}"/> response into a <see cref="CachedOutcome{T}"/>.
    /// </summary>
    private static CachedOutcome<T> FromFirstResponse<T>(ResponseData<T>? response)
        where T : class
    {
        if (response is null || !response.IsSuccessStatusCode)
        {
            return CachedOutcome<T>.Failed;
        }

        T? first = response.Data is { Count: > 0 } ? response.Data[0] : null;
        return new CachedOutcome<T>(Succeeded: true, Value: first);
    }

    /// <summary>
    /// Wraps a <typeparamref name="TResponse"/> deriving from <see cref="JsonApiResponse"/> into a <see cref="CachedOutcome{T}"/>.
    /// </summary>
    private static CachedOutcome<TResponse> FromResponse<TResponse>(TResponse? response)
        where TResponse : JsonApiResponse =>
        response is null || !response.IsSuccessStatusCode
            ? CachedOutcome<TResponse>.Failed
            : new CachedOutcome<TResponse>(Succeeded: true, Value: response);

    /// <summary>
    /// Resolves the workspace broadcaster ID from the lease or token metadata.
    /// </summary>
    private static string ResolveBroadcasterId(TwitchWorkspaceSessionLease lease) =>
        !string.IsNullOrWhiteSpace(lease.BroadcasterId)
            ? lease.BroadcasterId.Trim()
            : lease.TwitchSession.Token?.UserId?.Trim() ?? string.Empty;

    /// <summary>
    /// Resolves the moderator user ID required by moderator-scoped Helix read endpoints.
    /// </summary>
    private static string ResolveModeratorId(TwitchWorkspaceSessionLease lease, string broadcasterId) =>
        !string.IsNullOrWhiteSpace(lease.TwitchSession.Token?.UserId)
            ? lease.TwitchSession.Token.UserId.Trim()
            : broadcasterId;

    /// <summary>
    /// Resolves the effective <see cref="TimeProvider"/> from constructor injection, <see cref="ActionBlockPredicateContext.ServiceProvider"/>, or <see cref="TimeProvider.System"/>.
    /// </summary>
    private TimeProvider ResolveTimeProvider(ActionBlockPredicateContext context) =>
        this._timeProvider
        ?? context.ServiceProvider?.GetService<TimeProvider>()
        ?? TimeProvider.System;

    /// <summary>
    /// Normalizes a Twitch login handle by trimming whitespace, stripping leading <c>@</c> characters, and lowercasing with invariant culture.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Twitch login handles are normalized to lowercase invariant.")]
    private static string CleanHandle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string cleaned = raw.Trim().TrimStart('@').Trim();
        return string.IsNullOrEmpty(cleaned) ? string.Empty : cleaned.ToLowerInvariant();
    }

    /// <summary>
    /// Converts a <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/>, treating <see cref="DateTimeKind.Unspecified"/> as UTC.
    /// </summary>
    private static DateTimeOffset ToUtcDateTimeOffset(DateTime value) =>
        value.Kind == DateTimeKind.Local
            ? new DateTimeOffset(value.ToUniversalTime(), TimeSpan.Zero)
            : new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero);

    /// <summary>
    /// Formats a boolean as invariant lowercase <c>"true"</c> or <c>"false"</c>.
    /// </summary>
    private static string FormatBool(bool value) => value ? "true" : "false";

    /// <summary>
    /// Formats a nullable boolean as invariant lowercase <c>"true"</c>, <c>"false"</c>, or <see langword="null"/>.
    /// </summary>
    private static string? FormatNullableBool(bool? value) => value.HasValue ? FormatBool(value.Value) : null;

    /// <summary>
    /// Formats a nullable integer using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    private static string? FormatInt(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a tag list as a comma-separated string.
    /// </summary>
    private static string? FormatTags(IReadOnlyList<string>? tags) =>
        tags is { Count: > 0 } ? string.Join(", ", tags) : null;

    /// <summary>
    /// Determines whether an exception thrown by <c>StreamActions.Twitch</c> represents a recoverable scope, auth, serialization, or transport condition.
    /// </summary>
    private static bool IsRecoverableTwitchException(Exception ex, CancellationToken cancellationToken) =>
        ex is TwitchScopeMissingException
            or ScopeMissingException
            or TokenTypeException
            or InvalidOperationException
            or HttpRequestException
            or JsonException
            or ArgumentException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>
    /// Builds the complete list of Twitch read-state predicate descriptors.
    /// </summary>
    private static IReadOnlyList<ActionBlockPredicateDescriptor> CreateDescriptors()
    {
        string[] streamCategory = ["Twitch", "Stream"];
        string[] channelCategory = ["Twitch", "Channel"];
        string[] chatCategory = ["Twitch", "Chat"];
        string[] moderationCategory = ["Twitch", "Moderation"];
        string[] userCategory = ["Twitch", "User"];
        string[] pollsCategory = ["Twitch", "Polls"];
        string[] predictionsCategory = ["Twitch", "Predictions"];
        string[] adsCategory = ["Twitch", "Ads"];
        string[] channelPointsCategory = ["Twitch", "Channel Points"];
        string[] engagementCategory = ["Twitch", "Engagement"];
        string[] scheduleCategory = ["Twitch", "Schedule"];
        string[] guestStarCategory = ["Twitch", "Guest Star"];

        return
        [
            // Stream
            new("Twitch.Stream.IsLive", "Stream Is Live", streamCategory, ActionInputKind.Boolean, "Whether the Twitch channel is currently live."),
            new("Twitch.Stream.Title", "Stream Title", streamCategory, ActionInputKind.TemplateString, "Title of the currently live Twitch broadcast."),
            new("Twitch.Stream.Game", "Stream Game", streamCategory, ActionInputKind.TemplateString, "Game or category name of the currently live Twitch broadcast."),
            new("Twitch.Stream.GameId", "Stream Game ID", streamCategory, ActionInputKind.TemplateString, "Game or category ID of the currently live Twitch broadcast."),
            new("Twitch.Stream.ViewerCount", "Stream Viewer Count", streamCategory, ActionInputKind.Integer, "Current concurrent viewer count on the live Twitch broadcast."),
            new("Twitch.Stream.Language", "Stream Language", streamCategory, ActionInputKind.TemplateString, "ISO 639-1 language code of the live Twitch broadcast."),
            new("Twitch.Stream.Tags", "Stream Tags", streamCategory, ActionInputKind.TemplateString, "Comma-separated tags applied to the live Twitch broadcast."),
            new("Twitch.Stream.IsMature", "Stream Is Mature", streamCategory, ActionInputKind.Boolean, "Whether the live Twitch broadcast is flagged for mature audiences."),
            new("Twitch.Stream.UptimeMinutes", "Stream Uptime (Minutes)", streamCategory, ActionInputKind.Integer, "Elapsed broadcast duration in whole minutes."),

            // Channel
            new("Twitch.Channel.Title", "Channel Title", channelCategory, ActionInputKind.TemplateString, "Configured channel stream title."),
            new("Twitch.Channel.Game", "Channel Game", channelCategory, ActionInputKind.TemplateString, "Configured channel game or category name."),
            new("Twitch.Channel.GameId", "Channel Game ID", channelCategory, ActionInputKind.TemplateString, "Configured channel game or category ID."),
            new("Twitch.Channel.Language", "Channel Language", channelCategory, ActionInputKind.TemplateString, "Configured channel broadcast language."),
            new("Twitch.Channel.Delay", "Channel Delay (Seconds)", channelCategory, ActionInputKind.Integer, "Configured stream delay in seconds."),
            new("Twitch.Channel.Tags", "Channel Tags", channelCategory, ActionInputKind.TemplateString, "Comma-separated tags configured on the channel."),
            new("Twitch.Channel.IsBrandedContent", "Channel Is Branded Content", channelCategory, ActionInputKind.Boolean, "Whether the channel is marked as branded content."),
            new("Twitch.Channel.FollowerCount", "Channel Follower Count", channelCategory, ActionInputKind.Integer, "Total number of followers on the Twitch channel."),
            new("Twitch.Channel.SubscriberCount", "Channel Subscriber Count", channelCategory, ActionInputKind.Integer, "Total number of subscribers on the Twitch channel."),

            // Chat
            new("Twitch.Chat.SlowMode", "Chat Slow Mode", chatCategory, ActionInputKind.Boolean, "Whether chat slow mode is enabled."),
            new("Twitch.Chat.SlowModeWaitTime", "Chat Slow Mode Wait Time (Seconds)", chatCategory, ActionInputKind.Integer, "Minimum seconds between chat messages when slow mode is enabled."),
            new("Twitch.Chat.FollowerMode", "Chat Follower-Only Mode", chatCategory, ActionInputKind.Boolean, "Whether follower-only chat mode is enabled."),
            new("Twitch.Chat.FollowerModeDuration", "Chat Follower-Only Duration (Minutes)", chatCategory, ActionInputKind.Integer, "Required follow duration in minutes when follower-only mode is enabled."),
            new("Twitch.Chat.SubscriberMode", "Chat Subscriber-Only Mode", chatCategory, ActionInputKind.Boolean, "Whether subscriber-only chat mode is enabled."),
            new("Twitch.Chat.EmoteMode", "Chat Emote-Only Mode", chatCategory, ActionInputKind.Boolean, "Whether emote-only chat mode is enabled."),
            new("Twitch.Chat.UniqueChatMode", "Chat Unique-Message Mode", chatCategory, ActionInputKind.Boolean, "Whether unique-message (R9K) chat mode is enabled."),
            new("Twitch.Chat.NonModeratorChatDelay", "Chat Non-Moderator Delay", chatCategory, ActionInputKind.Boolean, "Whether non-moderator chat delay is enabled."),
            new("Twitch.Chat.NonModeratorChatDelayDuration", "Chat Non-Moderator Delay (Seconds)", chatCategory, ActionInputKind.Integer, "Chat delay duration in seconds for non-moderators."),
            new("Twitch.Chat.SharedChatActive", "Shared Chat Active", chatCategory, ActionInputKind.Boolean, "Whether the channel is participating in an active shared chat session."),
            new("Twitch.Chat.HasPinnedMessage", "Chat Has Pinned Message", chatCategory, ActionInputKind.Boolean, "Whether the chat room currently has at least one pinned message."),
            new("Twitch.Chat.PinnedMessageCount", "Chat Pinned Message Count", chatCategory, ActionInputKind.Integer, "Number of currently pinned messages in the chat room."),

            // Moderation
            new("Twitch.Moderation.ShieldModeActive", "Shield Mode Active", moderationCategory, ActionInputKind.Boolean, "Whether Twitch Shield Mode is currently active."),

            // User
            new("Twitch.User.IsVip", "User Is VIP", userCategory, ActionInputKind.Boolean, "Whether the target or triggering user is a VIP in the channel.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login"),
            new("Twitch.User.IsModerator", "User Is Moderator", userCategory, ActionInputKind.Boolean, "Whether the target or triggering user is a moderator in the channel.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login"),
            new("Twitch.User.IsBanned", "User Is Banned", userCategory, ActionInputKind.Boolean, "Whether the target or triggering user is banned or timed out in the channel.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login"),
            new("Twitch.User.IsFollower", "User Is Follower", userCategory, ActionInputKind.Boolean, "Whether the target or triggering user follows the channel.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login"),
            new("Twitch.User.IsSubscriber", "User Is Subscriber", userCategory, ActionInputKind.Boolean, "Whether the target or triggering user is subscribed to the channel.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login"),
            new("Twitch.User.SubscriptionTier", "User Subscription Tier", userCategory, ActionInputKind.SelectList, "Subscription tier (1000, 2000, or 3000) of the target or triggering user.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login", AllowedValues: _subscriptionTierValues),
            new("Twitch.User.IsGiftSubscription", "User Subscription Is Gift", userCategory, ActionInputKind.Boolean, "Whether the target or triggering user's subscription was gifted.", SupportsKeyArgument: true, ArgumentPlaceholder: "userId or login"),

            // Polls & Predictions
            new("Twitch.Poll.IsActive", "Poll Is Active", pollsCategory, ActionInputKind.Boolean, "Whether a Twitch poll is currently active."),
            new("Twitch.Poll.Title", "Latest Poll Title", pollsCategory, ActionInputKind.TemplateString, "Title of the most recent Twitch poll."),
            new("Twitch.Prediction.IsActive", "Prediction Is Active", predictionsCategory, ActionInputKind.Boolean, "Whether a Twitch prediction is currently active."),
            new("Twitch.Prediction.Status", "Latest Prediction Status", predictionsCategory, ActionInputKind.TemplateString, "Status of the most recent Twitch prediction."),
            new("Twitch.Prediction.Title", "Latest Prediction Title", predictionsCategory, ActionInputKind.TemplateString, "Title of the most recent Twitch prediction."),

            // Ads
            new("Twitch.Ads.SnoozeCount", "Ad Snooze Count", adsCategory, ActionInputKind.Integer, "Number of ad snoozes remaining for the channel."),
            new("Twitch.Ads.PrerollFreeTimeSeconds", "Ad Pre-Roll Free Seconds", adsCategory, ActionInputKind.Integer, "Remaining pre-roll-free time in seconds."),
            new("Twitch.Ads.NextAdAt", "Next Scheduled Ad (UTC)", adsCategory, ActionInputKind.DateTime, "ISO-8601 UTC timestamp of the next scheduled ad break."),

            // Channel Points
            new("Twitch.ChannelPoints.RewardIsEnabled", "Reward Is Enabled", channelPointsCategory, ActionInputKind.Boolean, "Whether the specified Channel Points custom reward is enabled.", SupportsKeyArgument: true, ArgumentPlaceholder: "rewardId"),
            new("Twitch.ChannelPoints.RewardIsPaused", "Reward Is Paused", channelPointsCategory, ActionInputKind.Boolean, "Whether the specified Channel Points custom reward is paused.", SupportsKeyArgument: true, ArgumentPlaceholder: "rewardId"),
            new("Twitch.ChannelPoints.RewardIsInStock", "Reward Is In Stock", channelPointsCategory, ActionInputKind.Boolean, "Whether the specified Channel Points custom reward is currently in stock.", SupportsKeyArgument: true, ArgumentPlaceholder: "rewardId"),
            new("Twitch.ChannelPoints.RewardCost", "Reward Cost", channelPointsCategory, ActionInputKind.Integer, "Cost in Channel Points for the specified custom reward.", SupportsKeyArgument: true, ArgumentPlaceholder: "rewardId"),

            // Engagement, Schedule & Guest Star
            new("Twitch.HypeTrain.IsActive", "Hype Train Is Active", engagementCategory, ActionInputKind.Boolean, "Whether a Hype Train is currently active on the channel."),
            new("Twitch.HypeTrain.Level", "Hype Train Level", engagementCategory, ActionInputKind.Integer, "Current level of the active Hype Train."),
            new("Twitch.Goals.HasActiveGoal", "Has Active Creator Goal", engagementCategory, ActionInputKind.Boolean, "Whether the broadcaster currently has at least one active creator goal."),
            new("Twitch.Charity.HasActiveCampaign", "Has Active Charity Campaign", engagementCategory, ActionInputKind.Boolean, "Whether the broadcaster currently has an active charity campaign."),
            new("Twitch.Schedule.IsOnVacation", "Schedule Is On Vacation", scheduleCategory, ActionInputKind.Boolean, "Whether the broadcaster's schedule indicates an active vacation window."),
            new("Twitch.GuestStar.IsSessionActive", "Guest Star Session Active", guestStarCategory, ActionInputKind.Boolean, "Whether a Guest Star session is currently active on the channel."),
        ];
    }

    #endregion Private Memoization And Formatting Helpers

    #region Private Nested Types

    /// <summary>
    /// Non-null wrapper record stored in <see cref="ActionBlockPredicateContext.EvaluationCache"/> for memoized Helix API calls.
    /// </summary>
    /// <typeparam name="T">The cached Helix response or entity type.</typeparam>
    /// <param name="Succeeded"><see langword="true"/> if the Helix API call succeeded (even with empty data); otherwise, <see langword="false"/>.</param>
    /// <param name="Value">The resolved payload value when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
    private sealed record CachedOutcome<T>(bool Succeeded, T? Value)
        where T : class
    {
        /// <summary>
        /// Gets a sentinel representing a failed or unavailable lookup.
        /// </summary>
        public static CachedOutcome<T> Failed { get; } = new(false, null);
    }

    #endregion Private Nested Types
}
