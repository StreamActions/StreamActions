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
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using System.Globalization;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Implements the built-in <c>!redeem</c> / <c>!bot redeem</c> command (<c>bot.redeem</c>)
/// for listing available loyalty store rewards and redeeming rewards by slug.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RedeemCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="loyaltyStoreService">Optional loyalty store service.</param>
/// <param name="settingsProvider">Optional loyalty settings provider for currency labels.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "redeem",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Redeem a loyalty store reward.")]
[method: ActivatorUtilitiesConstructor]
public sealed class RedeemCommandHandler(
    ILoyaltyStoreService? loyaltyStoreService = null,
    ILoyaltySettingsProvider? settingsProvider = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name used for loyalty store response templates.
    /// </summary>
    private const string _loyaltyModuleName = "loyalty";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!redeem</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["redeem"];

    /// <summary>
    /// Fallback English message when the loyalty store service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, the loyalty store is currently unavailable.";

    /// <summary>
    /// Fallback English message when no enabled store items exist.
    /// </summary>
    private const string _fallbackEmpty = "{sender}, there are no loyalty store rewards currently available.";

    /// <summary>
    /// Fallback English message listing enabled store items.
    /// </summary>
    private const string _fallbackList = "{sender}, available rewards: {1}";

    /// <summary>
    /// Fallback English message when a redemption succeeds without a custom template reply.
    /// </summary>
    private const string _fallbackSuccess = "{sender}, redeemed {1} for {2} {3}.";

    /// <summary>
    /// Fallback English message when a redemption is held for moderator review.
    /// </summary>
    private const string _fallbackPendingModeration = "{sender}, your redemption of {1} is awaiting moderator review.";

    /// <summary>
    /// Fallback English message when the requested item slug does not exist.
    /// </summary>
    private const string _fallbackItemNotFound = "{sender}, store reward '{1}' was not found.";

    /// <summary>
    /// Fallback English message when the requested item is disabled.
    /// </summary>
    private const string _fallbackItemDisabled = "{sender}, store reward '{1}' is currently disabled.";

    /// <summary>
    /// Fallback English message when an item requires the stream to be live.
    /// </summary>
    private const string _fallbackStreamOffline = "{sender}, '{1}' can only be redeemed while the stream is live.";

    /// <summary>
    /// Fallback English message when an item has reached its per-stream redemption cap.
    /// </summary>
    private const string _fallbackOutOfStock = "{sender}, '{1}' has reached its maximum redemptions for this stream.";

    /// <summary>
    /// Fallback English message when a global or user cooldown is active.
    /// </summary>
    private const string _fallbackCooldownActive = "{sender}, '{1}' is on cooldown. Try again in {2}s.";

    /// <summary>
    /// Fallback English message when the viewer does not have enough points.
    /// </summary>
    private const string _fallbackInsufficientPoints = "{sender}, you need {1} {2} to redeem '{3}'.";

    /// <summary>
    /// Fallback English message when a countdown timer rejection causes a point refund.
    /// </summary>
    private const string _fallbackTimerRejectedRefunded = "{sender}, '{1}' could not extend the timer ({2}). Your {3} {4} were refunded.";

    /// <summary>
    /// Fallback English message when a zero-cost countdown timer redemption is rejected.
    /// </summary>
    private const string _fallbackTimerRejected = "{sender}, '{1}' could not extend the timer ({2}).";

    /// <summary>
    /// Fallback English message when a template routine cancels and refunds points.
    /// </summary>
    private const string _fallbackCanceledRefunded = "{sender}, '{1}' was canceled ({2}). Your {3} {4} were refunded.";

    /// <summary>
    /// Fallback English message when a zero-cost template routine cancels.
    /// </summary>
    private const string _fallbackCanceled = "{sender}, '{1}' was canceled ({2}).";

    /// <summary>
    /// Fallback English message when moderation blocks viewer input and refunds points.
    /// </summary>
    private const string _fallbackModerationBlockedRefunded = "{sender}, '{1}' was blocked by moderation ({2}). Your {3} {4} were refunded.";

    /// <summary>
    /// Fallback English message when moderation blocks a zero-cost redemption.
    /// </summary>
    private const string _fallbackModerationBlocked = "{sender}, '{1}' was blocked by moderation ({2}).";

    /// <summary>
    /// Fallback English message when redemption execution fails and refunds points.
    /// </summary>
    private const string _fallbackFailedRefunded = "{sender}, '{1}' could not be completed ({2}). Your {3} {4} were refunded.";

    /// <summary>
    /// Fallback English message when a zero-cost redemption execution fails.
    /// </summary>
    private const string _fallbackFailed = "{sender}, '{1}' could not be completed ({2}).";

    /// <summary>
    /// Optional loyalty store service.
    /// </summary>
    private readonly ILoyaltyStoreService? _loyaltyStoreService = loyaltyStoreService;

    /// <summary>
    /// Optional loyalty settings provider for resolving currency names.
    /// </summary>
    private readonly ILoyaltySettingsProvider? _settingsProvider = settingsProvider;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.redeem";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "redeem";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ILoyaltyStoreService? storeService = this._loyaltyStoreService
            ?? (context.Services?.GetService(typeof(ILoyaltyStoreService)) as ILoyaltyStoreService);

        if (storeService is null)
        {
            await SendLoyaltyReplyAsync(
                context,
                effectiveLocalizer,
                "redeemUnavailable",
                _fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        ILoyaltySettingsProvider? settingsProvider = this._settingsProvider
            ?? (context.Services?.GetService(typeof(ILoyaltySettingsProvider)) as ILoyaltySettingsProvider);

        Guid workspaceId = context.Invocation.WorkspaceId;
        (string singular, string plural) = await ResolveCurrencyNamesAsync(settingsProvider, workspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0]))
        {
            IReadOnlyList<WorkspaceLoyaltyStoreItem> items = await storeService
                .GetItemsAsync(workspaceId, enabledOnly: true, cancellationToken)
                .ConfigureAwait(false);

            if (items.Count == 0)
            {
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemEmpty",
                    _fallbackEmpty,
                    [],
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            List<string> formattedItems = new(items.Count);
            foreach (WorkspaceLoyaltyStoreItem item in items)
            {
                string costText = item.CostPoints.ToString(CultureInfo.InvariantCulture);
                string currency = SelectCurrencyWord(item.CostPoints, singular, plural);
                formattedItems.Add($"{item.Slug} ({costText} {currency})");
            }

            await SendLoyaltyReplyAsync(
                context,
                effectiveLocalizer,
                "redeemList",
                _fallbackList,
                [string.Join(", ", formattedItems)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string slug = context.Arguments[0].Trim();
        string? userInput = ExtractUserInput(context, slug);
        IChatMessage? chatMessage = context.Invocation as IChatMessage;

        string userId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId
            : context.Invocation.Sender.Username;

        LoyaltyRedemptionRequest request = new(
            WorkspaceId: workspaceId,
            PlatformId: context.Invocation.PlatformId,
            PlatformUserId: userId,
            RedeemerLogin: context.Invocation.Sender.Username,
            RedeemerDisplayName: context.Invocation.Sender.DisplayName,
            ItemSlug: slug,
            UserInput: userInput,
            ChannelId: chatMessage?.Channel.ChannelId,
            ChannelName: chatMessage?.Channel.ChannelName,
            ActorDesignations: context.ActorIdentity.Designations);

        LoyaltyRedemptionResult result = await storeService
            .RedeemAsync(request, cancellationToken)
            .ConfigureAwait(false);

        string itemLabel = result.Item?.Title ?? result.Item?.Slug ?? slug;
        string itemSlugOrLabel = result.Item?.Slug ?? slug;
        long cost = result.Item?.CostPoints ?? result.PointsSpent;
        string costFormatted = cost.ToString(CultureInfo.InvariantCulture);
        string costCurrency = SelectCurrencyWord(cost, singular, plural);

        switch (result.Outcome)
        {
            case LoyaltyRedemptionOutcome.Fulfilled:
                if (!string.IsNullOrWhiteSpace(result.RenderedReply))
                {
                    await context.SendReplyAsync(result.RenderedReply, cancellationToken).ConfigureAwait(false);
                    return;
                }

                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemSuccess",
                    _fallbackSuccess,
                    [itemLabel, costFormatted, costCurrency],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.PendingModeration:
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemPendingModeration",
                    _fallbackPendingModeration,
                    [itemLabel],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.ItemNotFound:
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemItemNotFound",
                    _fallbackItemNotFound,
                    [slug],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.ItemDisabled:
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemItemDisabled",
                    _fallbackItemDisabled,
                    [itemSlugOrLabel],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.StreamOffline:
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemStreamOffline",
                    _fallbackStreamOffline,
                    [itemLabel],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.OutOfStock:
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemOutOfStock",
                    _fallbackOutOfStock,
                    [itemLabel],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.GlobalCooldownActive:
            case LoyaltyRedemptionOutcome.UserCooldownActive:
                int retrySeconds = Math.Max(1, (int)Math.Ceiling((result.RetryAfter ?? TimeSpan.Zero).TotalSeconds));
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemCooldownActive",
                    _fallbackCooldownActive,
                    [itemLabel, retrySeconds.ToString(CultureInfo.InvariantCulture)],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.InsufficientPoints:
                await SendLoyaltyReplyAsync(
                    context,
                    effectiveLocalizer,
                    "redeemInsufficientPoints",
                    _fallbackInsufficientPoints,
                    [costFormatted, costCurrency, itemLabel],
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.CountdownTimerRejected:
                await SendRefundAwareReplyAsync(
                    context,
                    effectiveLocalizer,
                    result.PointsRefunded,
                    "redeemTimerRejectedRefunded",
                    _fallbackTimerRejectedRefunded,
                    "redeemTimerRejected",
                    _fallbackTimerRejected,
                    itemLabel,
                    result.FailureReason ?? "Timer limit reached.",
                    costFormatted,
                    costCurrency,
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.TemplateCanceled:
                await SendRefundAwareReplyAsync(
                    context,
                    effectiveLocalizer,
                    result.PointsRefunded,
                    "redeemCanceledRefunded",
                    _fallbackCanceledRefunded,
                    "redeemCanceled",
                    _fallbackCanceled,
                    itemLabel,
                    result.FailureReason ?? "Canceled.",
                    costFormatted,
                    costCurrency,
                    cancellationToken).ConfigureAwait(false);
                return;

            case LoyaltyRedemptionOutcome.ModerationBlocked:
                await SendRefundAwareReplyAsync(
                    context,
                    effectiveLocalizer,
                    result.PointsRefunded,
                    "redeemModerationBlockedRefunded",
                    _fallbackModerationBlockedRefunded,
                    "redeemModerationBlocked",
                    _fallbackModerationBlocked,
                    itemLabel,
                    result.FailureReason ?? "Blocked by moderation.",
                    costFormatted,
                    costCurrency,
                    cancellationToken).ConfigureAwait(false);
                return;
            case LoyaltyRedemptionOutcome.ActionFlowFailed:
                break;
            case LoyaltyRedemptionOutcome.ExecutionFailed:
                break;
            default:
                await SendRefundAwareReplyAsync(
                    context,
                    effectiveLocalizer,
                    result.PointsRefunded,
                    "redeemFailedRefunded",
                    _fallbackFailedRefunded,
                    "redeemFailed",
                    _fallbackFailed,
                    itemLabel,
                    result.FailureReason ?? "Execution failed.",
                    costFormatted,
                    costCurrency,
                    cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Extracts optional viewer input following the item <paramref name="slug"/> from <paramref name="context"/>.
    /// </summary>
    private static string? ExtractUserInput(BuiltInCommandContext context, string slug)
    {
        if (context.Arguments.Count <= 1)
        {
            return null;
        }

        string trimmedRaw = context.Invocation.RawArguments.TrimStart();
        if (trimmedRaw.StartsWith(slug, StringComparison.OrdinalIgnoreCase))
        {
            string remainder = trimmedRaw[slug.Length..].Trim();
            return string.IsNullOrWhiteSpace(remainder) ? null : remainder;
        }

        string joined = string.Join(' ', context.Arguments.Skip(1)).Trim();
        return string.IsNullOrWhiteSpace(joined) ? null : joined;
    }

    /// <summary>
    /// Resolves singular and plural currency display names for a workspace.
    /// </summary>
    private static async ValueTask<(string Singular, string Plural)> ResolveCurrencyNamesAsync(
        ILoyaltySettingsProvider? settingsProvider,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (settingsProvider is null)
        {
            return ("point", "points");
        }

        (string singular, string plural) = await settingsProvider
            .GetCurrencyNameAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return (
            string.IsNullOrWhiteSpace(singular) ? "point" : singular.Trim(),
            string.IsNullOrWhiteSpace(plural) ? "points" : plural.Trim());
    }

    /// <summary>
    /// Selects singular or plural currency name for <paramref name="amount"/>.
    /// </summary>
    private static string SelectCurrencyWord(long amount, string singular, string plural) =>
        Math.Abs(amount) == 1L ? singular : plural;

    /// <summary>
    /// Sends either a refund-confirming failure reply or a zero-cost failure reply.
    /// </summary>
    private static ValueTask SendRefundAwareReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        bool pointsRefunded,
        string refundedKey,
        string refundedFallback,
        string noRefundKey,
        string noRefundFallback,
        string itemLabel,
        string reason,
        string costFormatted,
        string costCurrency,
        CancellationToken cancellationToken) =>
        pointsRefunded
            ? SendLoyaltyReplyAsync(
                context,
                localizer,
                refundedKey,
                refundedFallback,
                [itemLabel, reason, costFormatted, costCurrency],
                cancellationToken)
            : SendLoyaltyReplyAsync(
                context,
                localizer,
                noRefundKey,
                noRefundFallback,
                [itemLabel, reason],
                cancellationToken);

    /// <summary>
    /// Resolves a localized response template from the <c>loyalty</c> module and sends it through <paramref name="context"/>.
    /// </summary>
    private static async ValueTask SendLoyaltyReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        string? template = null;
        if (localizer is not null)
        {
            template = await localizer
                .GetResponseTemplateAsync(
                    context.Invocation.WorkspaceId,
                    _loyaltyModuleName,
                    responseKey,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        string formatted = CommandResponseFormatter.FormatTemplate(
            template ?? fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }
}
