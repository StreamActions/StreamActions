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
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Implements the built-in <c>!points</c> / <c>!bot points</c> command (<c>bot.points</c>)
/// for checking balances, viewing the leaderboard, transferring points, and managing balances.
/// </summary>
[Command(
    "points",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "View, transfer, or manage viewer loyalty points.")]
public sealed class PointsCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!points</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["points"];

    /// <summary>
    /// Default leaderboard entry count when omitted from <c>!points top</c>.
    /// </summary>
    private const int _defaultTopCount = 5;

    /// <summary>
    /// Maximum allowed leaderboard entry count for <c>!points top</c>.
    /// </summary>
    private const int _maxTopCount = 25;

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !points [user | top [count] | transfer <user> <amount> | add <user> <amount> | take <user> <amount> | set <user> <amount> | all <amount>]";

    /// <summary>
    /// Fallback English message when loyalty points service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, loyalty points are currently unavailable.";

    /// <summary>
    /// Fallback English response displaying the sender's own points balance.
    /// </summary>
    private const string _fallbackSelfBalance = "{sender}, you have {1} {2}.";

    /// <summary>
    /// Fallback English response displaying another viewer's points balance.
    /// </summary>
    private const string _fallbackUserBalance = "{sender}, {1} has {2} {3}.";

    /// <summary>
    /// Fallback English response when the leaderboard has no entries.
    /// </summary>
    private const string _fallbackTopEmpty = "{sender}, no loyalty leaderboard entries yet.";

    /// <summary>
    /// Fallback English response displaying the top points leaderboard.
    /// </summary>
    private const string _fallbackTopList = "{sender}, top {1}: {2}";

    /// <summary>
    /// Fallback English response when a transfer succeeds.
    /// </summary>
    private const string _fallbackTransferSuccess = "{sender}, transferred {1} {2} to {3}.";

    /// <summary>
    /// Fallback English response when a transfer fails.
    /// </summary>
    private const string _fallbackTransferFailed = "{sender}, transfer failed: {1}";

    /// <summary>
    /// Fallback English response when points are added to a viewer.
    /// </summary>
    private const string _fallbackAddSuccess = "{sender}, added {1} {2} to {3} (balance: {4}).";

    /// <summary>
    /// Fallback English response when points are removed from a viewer.
    /// </summary>
    private const string _fallbackTakeSuccess = "{sender}, removed {1} {2} from {3} (balance: {4}).";

    /// <summary>
    /// Fallback English response when a viewer's points balance is set explicitly.
    /// </summary>
    private const string _fallbackSetSuccess = "{sender}, set {1}'s balance to {2} {3}.";

    /// <summary>
    /// Fallback English response when points are awarded to all active viewers.
    /// </summary>
    private const string _fallbackAllSuccess = "{sender}, awarded {1} {2} to {3} active viewer(s).";

    /// <summary>
    /// Optional loyalty points service.
    /// </summary>
    private readonly ILoyaltyPointsService? _loyaltyPointsService;

    /// <summary>
    /// Optional viewer profile store for login-handle lookups.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore;

    /// <summary>
    /// Optional loyalty settings provider for localized currency names.
    /// </summary>
    private readonly ILoyaltySettingsProvider? _settingsProvider;

    /// <summary>
    /// Optional DI scope factory for resolving scoped <see cref="IPermissionService"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="PointsCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="loyaltyPointsService">Optional loyalty points service.</param>
    /// <param name="profileStore">Optional viewer profile store.</param>
    /// <param name="settingsProvider">Optional loyalty settings provider.</param>
    /// <param name="scopeFactory">Optional DI scope factory for permission checks.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public PointsCommandHandler(
        ILoyaltyPointsService? loyaltyPointsService = null,
        IViewerProfileStore? profileStore = null,
        ILoyaltySettingsProvider? settingsProvider = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(
            loyaltyPointsService,
            profileStore,
            settingsProvider,
            scopeFactory,
            permissionService: null,
            localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PointsCommandHandler"/> class with an explicit <see cref="IPermissionService"/> override for testing.
    /// </summary>
    /// <param name="loyaltyPointsService">Optional loyalty points service.</param>
    /// <param name="profileStore">Optional viewer profile store.</param>
    /// <param name="settingsProvider">Optional loyalty settings provider.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional direct permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal PointsCommandHandler(
        ILoyaltyPointsService? loyaltyPointsService,
        IViewerProfileStore? profileStore,
        ILoyaltySettingsProvider? settingsProvider,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._loyaltyPointsService = loyaltyPointsService;
        this._profileStore = profileStore;
        this._settingsProvider = settingsProvider;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.points";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "points";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Subcommand verbs are matched using normalized lowercase tokens.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        ILoyaltyPointsService? pointsService = this._loyaltyPointsService
            ?? (context.Services?.GetService(typeof(ILoyaltyPointsService)) as ILoyaltyPointsService);

        if (pointsService is null)
        {
            await SendFormattedReplyAsync(
                context,
                effectiveLocalizer,
                "pointsUnavailable",
                _fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        IViewerProfileStore? profileStore = this._profileStore
            ?? (context.Services?.GetService(typeof(IViewerProfileStore)) as IViewerProfileStore);
        ILoyaltySettingsProvider? settingsProvider = this._settingsProvider
            ?? (context.Services?.GetService(typeof(ILoyaltySettingsProvider)) as ILoyaltySettingsProvider);

        Guid workspaceId = context.Invocation.WorkspaceId;
        string platformId = context.Invocation.PlatformId;
        (string singular, string plural) = await ResolveCurrencyNamesAsync(settingsProvider, workspaceId, cancellationToken).ConfigureAwait(false);

        if (context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0]))
        {
            string senderId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
                ? context.Invocation.Sender.PlatformUserId
                : context.Invocation.Sender.Username;

            long balance = await pointsService.GetBalanceAsync(workspaceId, platformId, senderId, cancellationToken).ConfigureAwait(false);
            await SendFormattedReplyAsync(
                context,
                effectiveLocalizer,
                "pointsSelfBalance",
                _fallbackSelfBalance,
                [balance.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(balance, singular, plural)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string subCommand = context.Arguments[0].Trim().ToLowerInvariant();
        switch (subCommand)
        {
            case "top":
                await HandleTopAsync(context, pointsService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                return;

            case "transfer":
                await HandleTransferAsync(context, pointsService, profileStore, effectiveLocalizer, singular, plural, cancellationToken).ConfigureAwait(false);
                return;

            case "add":
                await this.HandleManageTargetAsync(context, pointsService, profileStore, effectiveLocalizer, singular, plural, isAdd: true, isSet: false, cancellationToken).ConfigureAwait(false);
                return;

            case "take":
                await this.HandleManageTargetAsync(context, pointsService, profileStore, effectiveLocalizer, singular, plural, isAdd: false, isSet: false, cancellationToken).ConfigureAwait(false);
                return;

            case "set":
                await this.HandleManageTargetAsync(context, pointsService, profileStore, effectiveLocalizer, singular, plural, isAdd: false, isSet: true, cancellationToken).ConfigureAwait(false);
                return;

            case "all":
                await this.HandleAllAsync(context, pointsService, effectiveLocalizer, singular, plural, cancellationToken).ConfigureAwait(false);
                return;

            default:
                await HandleTargetBalanceAsync(context, pointsService, profileStore, effectiveLocalizer, singular, plural, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Handles <c>!points top [count]</c>.
    /// </summary>
    private static async ValueTask HandleTopAsync(
        BuiltInCommandContext context,
        ILoyaltyPointsService pointsService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        int count = _defaultTopCount;
        if (context.Arguments.Count >= 2 && !string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            if (!int.TryParse(context.Arguments[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
                return;
            }

            count = Math.Clamp(parsed, 1, _maxTopCount);
        }

        IReadOnlyList<ViewerLoyaltyProfile> top = await pointsService
            .GetLeaderboardAsync(context.Invocation.WorkspaceId, count, cancellationToken)
            .ConfigureAwait(false);

        if (top.Count == 0)
        {
            await SendFormattedReplyAsync(
                context,
                localizer,
                "pointsTopEmpty",
                _fallbackTopEmpty,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        List<string> formattedEntries = new(top.Count);
        for (int i = 0; i < top.Count; i++)
        {
            ViewerLoyaltyProfile entry = top[i];
            string display = !string.IsNullOrWhiteSpace(entry.LastKnownDisplayName)
                ? entry.LastKnownDisplayName
                : !string.IsNullOrWhiteSpace(entry.LastKnownLogin)
                    ? entry.LastKnownLogin
                    : entry.PlatformUserId;
            formattedEntries.Add($"{i + 1}. {display} ({entry.Points.ToString(CultureInfo.InvariantCulture)})");
        }

        await SendFormattedReplyAsync(
            context,
            localizer,
            "pointsTopList",
            _fallbackTopList,
            [top.Count.ToString(CultureInfo.InvariantCulture), string.Join(", ", formattedEntries)],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!points transfer &lt;user&gt; &lt;amount&gt;</c>.
    /// </summary>
    private static async ValueTask HandleTransferAsync(
        BuiltInCommandContext context,
        ILoyaltyPointsService pointsService,
        IViewerProfileStore? profileStore,
        IStreamActionsLocalizer? localizer,
        string singular,
        string plural,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 3
            || !TryCleanTargetToken(context.Arguments[1], out string cleanTarget)
            || !long.TryParse(context.Arguments[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long amount)
            || amount <= 0L)
        {
            await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        string platformId = context.Invocation.PlatformId;
        string senderId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId
            : context.Invocation.Sender.Username;

        (string targetUserId, string targetDisplay) = await ResolveTargetIdentityAsync(
            profileStore,
            workspaceId,
            platformId,
            cleanTarget,
            cancellationToken).ConfigureAwait(false);

        PointTransferResult result = await pointsService
            .TransferPointsAsync(workspaceId, platformId, senderId, targetUserId, amount, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await SendFormattedReplyAsync(
                context,
                localizer,
                "pointsTransferFailed",
                _fallbackTransferFailed,
                [result.FailureReason ?? "Insufficient points."],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendFormattedReplyAsync(
            context,
            localizer,
            "pointsTransferSuccess",
            _fallbackTransferSuccess,
            [amount.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(amount, singular, plural), targetDisplay],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!points add|take|set &lt;user&gt; &lt;amount&gt;</c> after verifying <see cref="BuiltInPermissionKeys.UiLoyaltyManage"/>.
    /// </summary>
    private async ValueTask HandleManageTargetAsync(
        BuiltInCommandContext context,
        ILoyaltyPointsService pointsService,
        IViewerProfileStore? profileStore,
        IStreamActionsLocalizer? localizer,
        string singular,
        string plural,
        bool isAdd,
        bool isSet,
        CancellationToken cancellationToken)
    {
        if (!await this.CanManageLoyaltyAsync(context, cancellationToken).ConfigureAwait(false))
        {
            context.Result = CommandDispatchResult.Rejected(
                CommandDispatchStatus.PermissionDenied,
                context.MatchedTrigger,
                "You do not have permission to manage loyalty points.");
            return;
        }

        if (context.Arguments.Count < 3
            || !TryCleanTargetToken(context.Arguments[1], out string cleanTarget)
            || !long.TryParse(context.Arguments[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long amount)
            || (isSet ? amount < 0L : amount <= 0L))
        {
            await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        string platformId = context.Invocation.PlatformId;
        (string targetUserId, string targetDisplay) = await ResolveTargetIdentityAsync(
            profileStore,
            workspaceId,
            platformId,
            cleanTarget,
            cancellationToken).ConfigureAwait(false);

        if (isSet)
        {
            ViewerLoyaltyProfile updated = await pointsService
                .SetPointsAsync(workspaceId, platformId, targetUserId, amount, cancellationToken)
                .ConfigureAwait(false);

            await SendFormattedReplyAsync(
                context,
                localizer,
                "pointsSetSuccess",
                _fallbackSetSuccess,
                [targetDisplay, updated.Points.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(updated.Points, singular, plural)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (isAdd)
        {
            ViewerLoyaltyProfile updated = await pointsService
                .AddPointsAsync(workspaceId, platformId, targetUserId, amount, cancellationToken)
                .ConfigureAwait(false);

            await SendFormattedReplyAsync(
                context,
                localizer,
                "pointsAddSuccess",
                _fallbackAddSuccess,
                [amount.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(amount, singular, plural), targetDisplay, updated.Points.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        ViewerLoyaltyProfile taken = await pointsService
            .TakePointsAsync(workspaceId, platformId, targetUserId, amount, cancellationToken)
            .ConfigureAwait(false);

        await SendFormattedReplyAsync(
            context,
            localizer,
            "pointsTakeSuccess",
            _fallbackTakeSuccess,
            [amount.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(amount, singular, plural), targetDisplay, taken.Points.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!points all &lt;amount&gt;</c> after verifying <see cref="BuiltInPermissionKeys.UiLoyaltyManage"/>.
    /// </summary>
    private async ValueTask HandleAllAsync(
        BuiltInCommandContext context,
        ILoyaltyPointsService pointsService,
        IStreamActionsLocalizer? localizer,
        string singular,
        string plural,
        CancellationToken cancellationToken)
    {
        if (!await this.CanManageLoyaltyAsync(context, cancellationToken).ConfigureAwait(false))
        {
            context.Result = CommandDispatchResult.Rejected(
                CommandDispatchStatus.PermissionDenied,
                context.MatchedTrigger,
                "You do not have permission to manage loyalty points.");
            return;
        }

        if (context.Arguments.Count < 2
            || !long.TryParse(context.Arguments[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long amount)
            || amount <= 0L)
        {
            await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        int awardedCount = await pointsService
            .GiveAllActiveAsync(context.Invocation.WorkspaceId, amount, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await SendFormattedReplyAsync(
            context,
            localizer,
            "pointsAllSuccess",
            _fallbackAllSuccess,
            [amount.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(amount, singular, plural), awardedCount.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!points &lt;user&gt;</c>.
    /// </summary>
    private static async ValueTask HandleTargetBalanceAsync(
        BuiltInCommandContext context,
        ILoyaltyPointsService pointsService,
        IViewerProfileStore? profileStore,
        IStreamActionsLocalizer? localizer,
        string singular,
        string plural,
        CancellationToken cancellationToken)
    {
        if (!TryCleanTargetToken(context.Arguments[0], out string cleanTarget))
        {
            await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        string platformId = context.Invocation.PlatformId;
        (string targetUserId, string targetDisplay) = await ResolveTargetIdentityAsync(
            profileStore,
            workspaceId,
            platformId,
            cleanTarget,
            cancellationToken).ConfigureAwait(false);

        long balance = await pointsService
            .GetBalanceAsync(workspaceId, platformId, targetUserId, cancellationToken)
            .ConfigureAwait(false);

        await SendFormattedReplyAsync(
            context,
            localizer,
            "pointsUserBalance",
            _fallbackUserBalance,
            [targetDisplay, balance.ToString(CultureInfo.InvariantCulture), SelectCurrencyWord(balance, singular, plural)],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks whether the invoking user holds <see cref="BuiltInPermissionKeys.UiLoyaltyManage"/>.
    /// </summary>
    private async ValueTask<bool> CanManageLoyaltyAsync(
        BuiltInCommandContext context,
        CancellationToken cancellationToken)
    {
        if (context.ActorIdentity.IsRoot
            || context.ActorIdentity.IsGlobalAdmin
            || context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Broadcaster))
        {
            return true;
        }

        IPermissionService? directService = this._permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);
        if (directService is not null)
        {
            return await directService
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, BuiltInPermissionKeys.UiLoyaltyManage, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? scopedService = scope.ServiceProvider.GetService<IPermissionService>();
                if (scopedService is not null)
                {
                    return await scopedService
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, BuiltInPermissionKeys.UiLoyaltyManage, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Resolves a target token by login handle first, falling back to literal platform user identifier.
    /// </summary>
    private static async ValueTask<(string PlatformUserId, string DisplayName)> ResolveTargetIdentityAsync(
        IViewerProfileStore? profileStore,
        Guid workspaceId,
        string platformId,
        string cleanTarget,
        CancellationToken cancellationToken)
    {
        if (profileStore is not null)
        {
            ViewerLoyaltyProfile? byLogin = await profileStore
                .GetProfileByLoginAsync(workspaceId, platformId, cleanTarget, cancellationToken)
                .ConfigureAwait(false);

            if (byLogin is not null)
            {
                string display = !string.IsNullOrWhiteSpace(byLogin.LastKnownDisplayName)
                    ? byLogin.LastKnownDisplayName
                    : !string.IsNullOrWhiteSpace(byLogin.LastKnownLogin)
                        ? byLogin.LastKnownLogin
                        : cleanTarget;
                return (byLogin.PlatformUserId, display);
            }

            ViewerLoyaltyProfile? byId = await profileStore
                .GetProfileAsync(workspaceId, platformId, cleanTarget, cancellationToken)
                .ConfigureAwait(false);

            if (byId is not null)
            {
                string display = !string.IsNullOrWhiteSpace(byId.LastKnownDisplayName)
                    ? byId.LastKnownDisplayName
                    : !string.IsNullOrWhiteSpace(byId.LastKnownLogin)
                        ? byId.LastKnownLogin
                        : cleanTarget;
                return (byId.PlatformUserId, display);
            }
        }

        return (cleanTarget, cleanTarget);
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
    /// Trims and strips any leading <c>@</c> prefix from a user argument token.
    /// </summary>
    private static bool TryCleanTargetToken(string? rawToken, out string cleaned)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            cleaned = string.Empty;
            return false;
        }

        cleaned = rawToken.Trim().TrimStart('@');
        return !string.IsNullOrWhiteSpace(cleaned);
    }

    /// <summary>
    /// Sends the localized usage reply for <c>!points</c>.
    /// </summary>
    private static ValueTask SendUsageAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken) =>
        SendFormattedReplyAsync(
            context,
            localizer,
            "pointsUsage",
            _fallbackUsage,
            [],
            cancellationToken);

    /// <summary>
    /// Formats and sends a localized core response message through <paramref name="context"/>.
    /// </summary>
    private static async ValueTask SendFormattedReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        string formatted = await CommandResponseFormatter.FormatCoreResponseAsync(
            localizer,
            context.Invocation.WorkspaceId,
            responseKey,
            fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs,
            cancellationToken).ConfigureAwait(false);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }
}
