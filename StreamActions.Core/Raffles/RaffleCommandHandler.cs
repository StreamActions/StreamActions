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
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Raffles;

/// <summary>
/// Implements the built-in <c>!raffle [slug] &lt;open|lock|unlock|close|draw|reroll|cancel|enter|status&gt;</c>
/// and <c>!bot raffle</c> command (<c>bot.raffle</c>) for entering, checking status, drawing winners,
/// and managing multi-instance workspace raffles.
/// </summary>
[Command(
    "raffle",
    Aliases = ["raffles", "giveaway"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Enter, check status, draw winners, or manage multi-instance workspace raffles.")]
public sealed class RaffleCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name for raffle responses.
    /// </summary>
    private const string _rafflesModuleName = "raffles";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!raffle</c> and <c>!giveaway</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["raffle", "giveaway"];

    /// <summary>
    /// Set of recognized raffle sub-command action verbs.
    /// </summary>
    private static readonly HashSet<string> _knownActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "open",
        "lock",
        "unlock",
        "close",
        "draw",
        "reroll",
        "cancel",
        "enter",
        "status",
    };

    /// <summary>
    /// Fallback English message when the raffle service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, raffles are currently unavailable.";

    /// <summary>
    /// Fallback English message when no active primary raffle exists.
    /// </summary>
    private const string _fallbackNoPrimary = "{sender}, there is no active primary raffle right now.";

    /// <summary>
    /// Fallback English message when a raffle slug is not found.
    /// </summary>
    private const string _fallbackNotFound = "{sender}, raffle '{1}' was not found.";

    /// <summary>
    /// Fallback English status summary for <c>!raffle</c> or <c>!raffle status</c>.
    /// </summary>
    private const string _fallbackStatus = "{sender}, raffle '{1}' ({2}) is {3}: {4} entrant(s), {5} ticket(s), {6} winner(s).";

    /// <summary>
    /// Fallback English confirmation when a raffle is opened.
    /// </summary>
    private const string _fallbackOpened = "{sender}, raffle '{1}' ({2}) is now open.";

    /// <summary>
    /// Fallback English confirmation when a raffle is locked.
    /// </summary>
    private const string _fallbackLocked = "{sender}, raffle '{1}' ({2}) is now locked.";

    /// <summary>
    /// Fallback English confirmation when a raffle is unlocked.
    /// </summary>
    private const string _fallbackUnlocked = "{sender}, raffle '{1}' ({2}) is now unlocked and open.";

    /// <summary>
    /// Fallback English confirmation when a raffle is closed.
    /// </summary>
    private const string _fallbackClosed = "{sender}, raffle '{1}' ({2}) is now closed.";

    /// <summary>
    /// Fallback English confirmation when a raffle is canceled without refunds.
    /// </summary>
    private const string _fallbackCanceled = "{sender}, raffle '{1}' ({2}) was canceled ({3} entry/entries cleared).";

    /// <summary>
    /// Fallback English confirmation when a raffle is canceled with point refunds.
    /// </summary>
    private const string _fallbackCanceledRefunded = "{sender}, raffle '{1}' ({2}) was canceled ({3} entry/entries cleared, {4} points refunded across {5} entrant(s)).";

    /// <summary>
    /// Fallback English announcement when a winner is drawn.
    /// </summary>
    private const string _fallbackWinnerDrawn = "{sender}, winner #{1} drawn for '{2}': {3}!";

    /// <summary>
    /// Fallback English announcement when a winner is rerolled.
    /// </summary>
    private const string _fallbackWinnerRerolled = "{sender}, rerolled winner #{1} for '{2}': {3}!";

    /// <summary>
    /// Fallback English failure notice when drawing a winner fails.
    /// </summary>
    private const string _fallbackDrawFailed = "{sender}, could not draw a winner for '{1}': {2}.";

    /// <summary>
    /// Fallback English confirmation when a viewer enters a raffle.
    /// </summary>
    private const string _fallbackEntered = "{sender}, you entered '{1}' with {2} ticket(s)!";

    /// <summary>
    /// Fallback English failure notice when entering a raffle fails.
    /// </summary>
    private const string _fallbackEnterFailed = "{sender}, could not enter '{1}': {2}.";

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !raffle [slug] <open|lock|unlock|close|draw|reroll|cancel|enter|status>";

    /// <summary>
    /// Optional raffle service.
    /// </summary>
    private readonly IRaffleService? _raffleService;

    /// <summary>
    /// Optional DI scope factory for permission checks.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="RaffleCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="raffleService">Optional raffle service.</param>
    /// <param name="scopeFactory">Optional DI scope factory for permission evaluation.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public RaffleCommandHandler(
        IRaffleService? raffleService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(raffleService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RaffleCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="raffleService">Optional raffle service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional explicit permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal RaffleCommandHandler(
        IRaffleService? raffleService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._raffleService = raffleService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.raffle";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "raffle";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Sub-command verbs and identifiers are normalized to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        IRaffleService? service = this._raffleService
            ?? (context.Services?.GetService(typeof(IRaffleService)) as IRaffleService);

        if (service is null)
        {
            await SendReplyAsync(context, effectiveLocalizer, "raffleUnavailable", _fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        IReadOnlyList<string> args = context.Arguments;

        if (args.Count == 0 || string.IsNullOrWhiteSpace(args[0]))
        {
            WorkspaceRaffle? primary = await service.GetPrimaryActiveAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (primary is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "raffleNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }

            await SendStatusReplyAsync(context, effectiveLocalizer, primary, cancellationToken).ConfigureAwait(false);
            return;
        }

        string firstToken = args[0].Trim();
        string? explicitSlug = null;
        string? action = null;
        int requestedEntries = 1;

        if (_knownActions.Contains(firstToken))
        {
            action = firstToken.ToLowerInvariant();
            if (string.Equals(action, "enter", StringComparison.Ordinal))
            {
                if (args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]))
                {
                    if (int.TryParse(args[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCount))
                    {
                        requestedEntries = parsedCount;
                    }
                    else
                    {
                        explicitSlug = args[1].Trim();
                        if (args.Count >= 3 && !string.IsNullOrWhiteSpace(args[2]))
                        {
                            if (!int.TryParse(args[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slugCount))
                            {
                                await SendReplyAsync(context, effectiveLocalizer, "raffleUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            requestedEntries = slugCount;
                        }
                    }
                }
            }
            else if (args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]))
            {
                explicitSlug = args[1].Trim();
            }
        }
        else
        {
            explicitSlug = firstToken;
            if (args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]))
            {
                string secondToken = args[1].Trim();
                if (!_knownActions.Contains(secondToken))
                {
                    await SendReplyAsync(context, effectiveLocalizer, "raffleUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                action = secondToken.ToLowerInvariant();
                if (string.Equals(action, "enter", StringComparison.Ordinal)
                    && args.Count >= 3
                    && !string.IsNullOrWhiteSpace(args[2]))
                {
                    if (!int.TryParse(args[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slugCount))
                    {
                        await SendReplyAsync(context, effectiveLocalizer, "raffleUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    requestedEntries = slugCount;
                }
            }
        }

        WorkspaceRaffle? targetRaffle;
        if (explicitSlug is not null)
        {
            targetRaffle = await service.GetBySlugAsync(workspaceId, explicitSlug, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (targetRaffle is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "raffleNotFound", _fallbackNotFound, [explicitSlug], cancellationToken).ConfigureAwait(false);
                return;
            }
        }
        else
        {
            targetRaffle = await service.GetPrimaryActiveAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (targetRaffle is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "raffleNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (action is null or "status")
        {
            await SendStatusReplyAsync(context, effectiveLocalizer, targetRaffle, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.Equals(action, "enter", StringComparison.Ordinal))
        {
            await ExecuteEnterAsync(context, service, effectiveLocalizer, targetRaffle, requestedEntries, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!await this.CanManageRafflesAsync(context, cancellationToken).ConfigureAwait(false))
        {
            context.Result = CommandDispatchResult.Rejected(
                CommandDispatchStatus.PermissionDenied,
                context.MatchedTrigger,
                "You do not have permission to manage workspace raffles.");
            return;
        }

        await ExecuteManagementActionAsync(
            context,
            service,
            effectiveLocalizer,
            targetRaffle,
            action,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Enters the invoking viewer into <paramref name="raffle"/> via <see cref="IRaffleService.EnterAsync"/>.
    /// </summary>
    internal static async ValueTask ExecuteEnterAsync(
        BuiltInCommandContext context,
        IRaffleService service,
        IStreamActionsLocalizer? localizer,
        WorkspaceRaffle raffle,
        int requestedEntries,
        CancellationToken cancellationToken)
    {
        string senderId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

        RaffleEnterResult result = await service.EnterAsync(
            new RaffleEnterRequest(
                WorkspaceId: context.Invocation.WorkspaceId,
                RaffleId: raffle.Id,
                PlatformId: context.Invocation.PlatformId,
                PlatformUserId: senderId,
                DisplayName: context.Invocation.Sender.DisplayName,
                RequestedEntries: requestedEntries,
                IsNonChatChannel: false,
                Designations: context.ActorIdentity.Designations),
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.Entry is null)
        {
            await SendReplyAsync(
                context,
                localizer,
                "raffleEnterFailed",
                _fallbackEnterFailed,
                [raffle.Title, FormatFailureReason(result.FailureReason)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendReplyAsync(
            context,
            localizer,
            "raffleEntered",
            _fallbackEntered,
            [
                raffle.Title,
                result.Entry.EffectiveTickets.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes raffle management actions (<c>open</c>, <c>lock</c>, <c>unlock</c>, <c>close</c>, <c>draw</c>, <c>reroll</c>, <c>cancel</c>).
    /// </summary>
    private static async ValueTask ExecuteManagementActionAsync(
        BuiltInCommandContext context,
        IRaffleService service,
        IStreamActionsLocalizer? localizer,
        WorkspaceRaffle raffle,
        string action,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;

        switch (action)
        {
            case "open":
                try
                {
                    WorkspaceRaffle opened = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "raffleOpened", _fallbackOpened, [opened.Title, opened.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "raffleActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "lock":
                try
                {
                    WorkspaceRaffle locked = await service.LockAsync(workspaceId, raffle.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "raffleLocked", _fallbackLocked, [locked.Title, locked.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "raffleActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "unlock":
                try
                {
                    WorkspaceRaffle unlocked = await service.UnlockAsync(workspaceId, raffle.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "raffleUnlocked", _fallbackUnlocked, [unlocked.Title, unlocked.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "raffleActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "close":
                try
                {
                    WorkspaceRaffle closed = await service.CloseAsync(workspaceId, raffle.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "raffleClosed", _fallbackClosed, [closed.Title, closed.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "raffleActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "draw":
            case "reroll":
                bool isReroll = string.Equals(action, "reroll", StringComparison.Ordinal);
                RaffleDrawResult drawResult = await service.DrawWinnerAsync(workspaceId, raffle.Id, isReroll, cancellationToken).ConfigureAwait(false);
                if (!drawResult.Succeeded || drawResult.Winner is null)
                {
                    await SendReplyAsync(
                        context,
                        localizer,
                        "raffleDrawFailed",
                        _fallbackDrawFailed,
                        [raffle.Title, FormatFailureReason(drawResult.FailureReason)],
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                string responseKey = isReroll ? "raffleWinnerRerolled" : "raffleWinnerDrawn";
                string fallback = isReroll ? _fallbackWinnerRerolled : _fallbackWinnerDrawn;
                await SendReplyAsync(
                    context,
                    localizer,
                    responseKey,
                    fallback,
                    [
                        drawResult.Winner.DrawSequence.ToString(CultureInfo.InvariantCulture),
                        raffle.Title,
                        drawResult.Winner.DisplayName,
                    ],
                    cancellationToken).ConfigureAwait(false);
                return;

            case "cancel":
                try
                {
                    RaffleCancelResult cancelResult = await service.CancelAndClearAsync(workspaceId, raffle.Id, cancellationToken).ConfigureAwait(false);
                    if (cancelResult.TotalPointsRefunded > 0L)
                    {
                        await SendReplyAsync(
                            context,
                            localizer,
                            "raffleCanceledRefunded",
                            _fallbackCanceledRefunded,
                            [
                                cancelResult.Raffle.Title,
                                cancelResult.Raffle.Slug,
                                cancelResult.ClearedEntryCount.ToString(CultureInfo.InvariantCulture),
                                cancelResult.TotalPointsRefunded.ToString(CultureInfo.InvariantCulture),
                                cancelResult.RefundedCount.ToString(CultureInfo.InvariantCulture),
                            ],
                            cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await SendReplyAsync(
                            context,
                            localizer,
                            "raffleCanceled",
                            _fallbackCanceled,
                            [
                                cancelResult.Raffle.Title,
                                cancelResult.Raffle.Slug,
                                cancelResult.ClearedEntryCount.ToString(CultureInfo.InvariantCulture),
                            ],
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "raffleActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            default:
                await SendReplyAsync(context, localizer, "raffleUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Checks whether the invoking actor holds <see cref="RafflesPlugin.UiRafflesManagePermissionKey"/>.
    /// </summary>
    private async ValueTask<bool> CanManageRafflesAsync(
        BuiltInCommandContext context,
        CancellationToken cancellationToken)
    {
        if (context.ActorIdentity.IsRoot
            || context.ActorIdentity.IsGlobalAdmin
            || context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Broadcaster))
        {
            return true;
        }

        IPermissionService? direct = this._permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);
        if (direct is not null)
        {
            return await direct
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, RafflesPlugin.UiRafflesManagePermissionKey, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? scoped = scope.ServiceProvider.GetService<IPermissionService>();
                if (scoped is not null)
                {
                    return await scoped
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, RafflesPlugin.UiRafflesManagePermissionKey, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Maps machine-readable failure codes to human-readable chat explanations.
    /// </summary>
    /// <param name="reason">The normalized failure reason.</param>
    /// <returns>A human-readable failure message.</returns>
    public static string FormatFailureReason(string? reason) => reason switch
    {
        "raffle_not_open" => "the raffle is not open",
        "raffle_not_drawable" => "the raffle must be open or locked to draw",
        "no_eligible_entries" => "there are no eligible entries remaining in the pool",
        "invalid_entry_count" => "entry count must be at least 1",
        "max_entries_reached" => "you have reached the maximum entries allowed",
        "already_won" => "you have already won this raffle",
        "insufficient_points" => "insufficient loyalty points",
        "insufficient_points_balance" => "minimum points balance not met",
        "platform_not_allowed" => "this platform is not allowed for this raffle",
        "linked_platform_required" => "an eligible linked platform account is required",
        "follower_required" => "followers only",
        "vip_required" => "VIPs only",
        "subscription_tier_required" => "required subscription tier not met",
        "discord_role_required" => "required Discord role not held",
        "custom_group_required" => "required permission group membership not met",
        null => "action rejected",
        _ => reason,
    };

    /// <summary>
    /// Sends a summary status reply for <paramref name="raffle"/>.
    /// </summary>
    private static ValueTask SendStatusReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        WorkspaceRaffle raffle,
        CancellationToken cancellationToken)
    {
        int totalTickets = raffle.Entries
            .Where(static e => !e.IsRemovedFromPool)
            .Sum(static e => e.EffectiveTickets);

        return SendReplyAsync(
            context,
            localizer,
            "raffleStatus",
            _fallbackStatus,
            [
                raffle.Title,
                raffle.Slug,
                raffle.Status.ToString(),
                raffle.Entries.Count.ToString(CultureInfo.InvariantCulture),
                totalTickets.ToString(CultureInfo.InvariantCulture),
                raffle.Winners.Count.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken);
    }

    /// <summary>
    /// Resolves a localized response template from the <c>raffles</c> module and sends it via <paramref name="context"/>.
    /// </summary>
    private static async ValueTask SendReplyAsync(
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
                    _rafflesModuleName,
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

