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

namespace StreamActions.Core.Betting;

/// <summary>
/// Implements the built-in <c>!bet</c> / <c>!bot bet</c> command (<c>bot.bet</c>) for placing bets
/// (<c>!bet &lt;option&gt; &lt;amount|all|half|25%&gt;</c>) and managing betting pools
/// (<c>!bet open|lock|win|cancel|status</c>).
/// </summary>
[Command(
    "bet",
    Aliases = ["betting", "wager"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Place wagers or manage multi-option workspace betting pools.")]
public sealed class BetCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name for betting responses.
    /// </summary>
    private const string _bettingModuleName = "betting";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!bet</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["bet"];

    /// <summary>
    /// Fallback English message when the betting service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, betting is currently unavailable.";

    /// <summary>
    /// Fallback English message when no active betting pool exists.
    /// </summary>
    private const string _fallbackNoActivePool = "{sender}, there is no active betting pool right now.";

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bet <option> <amount|all|half|25%> or !bet <open|lock|win|cancel|status>";

    /// <summary>
    /// Fallback English status summary for <c>!bet</c> or <c>!bet status</c>.
    /// </summary>
    private const string _fallbackStatus = "{sender}, betting '{1}' ({2}) [{3}]: {4} ({5} pts across {6} bet(s)).";

    /// <summary>
    /// Fallback English confirmation when a pool is opened.
    /// </summary>
    private const string _fallbackOpened = "{sender}, betting '{1}' ({2}) is now open: {3}";

    /// <summary>
    /// Fallback English confirmation when a pool is locked.
    /// </summary>
    private const string _fallbackLocked = "{sender}, betting '{1}' ({2}) is now locked.";

    /// <summary>
    /// Fallback English confirmation when a pool is resolved.
    /// </summary>
    private const string _fallbackResolved = "{sender}, betting '{1}' resolved! Winner: #{2} {3}. Paid out {4} points to {5} winner(s).";

    /// <summary>
    /// Fallback English confirmation when a pool is canceled and bets refunded.
    /// </summary>
    private const string _fallbackCanceled = "{sender}, betting '{1}' ({2}) was canceled and {3} points were refunded across {4} bet(s).";

    /// <summary>
    /// Fallback English confirmation when a viewer wager is placed.
    /// </summary>
    private const string _fallbackBetPlaced = "{sender}, bet {1} points on #{2} {3} in '{4}'.";

    /// <summary>
    /// Fallback English failure notice when a wager is rejected.
    /// </summary>
    private const string _fallbackBetFailed = "{sender}, could not place bet: {1}.";

    /// <summary>
    /// Optional betting service.
    /// </summary>
    private readonly IBettingService? _bettingService;

    /// <summary>
    /// Optional DI scope factory for permission checks.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional explicit permission service override for unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="BetCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="bettingService">Optional betting service.</param>
    /// <param name="scopeFactory">Optional DI scope factory for permission checks.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public BetCommandHandler(
        IBettingService? bettingService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(bettingService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BetCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="bettingService">Optional betting service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional explicit permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal BetCommandHandler(
        IBettingService? bettingService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._bettingService = bettingService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.bet";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "bet";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Command sub-commands and identifiers are normalized to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        IBettingService? service = this._bettingService
            ?? (context.Services?.GetService(typeof(IBettingService)) as IBettingService);

        if (service is null)
        {
            await SendReplyAsync(context, effectiveLocalizer, "betUnavailable", _fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<string> args = context.Arguments;
        string rawArgs = !string.IsNullOrWhiteSpace(context.RawArguments)
            ? context.RawArguments.Trim()
            : string.Join(' ', args).Trim();

        if (args.Count == 0 || string.IsNullOrWhiteSpace(rawArgs))
        {
            await HandleStatusAsync(context, service, effectiveLocalizer, slug: null, cancellationToken).ConfigureAwait(false);
            return;
        }

        string firstToken = args[0].Trim().ToLowerInvariant();
        switch (firstToken)
        {
            case "status":
                string? statusSlug = args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]) ? args[1].Trim() : null;
                await HandleStatusAsync(context, service, effectiveLocalizer, statusSlug, cancellationToken).ConfigureAwait(false);
                return;

            case "open":
                if (!await this.EnsureManagePermissionAsync(context, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await HandleOpenAsync(context, service, effectiveLocalizer, ExtractRemainderAfterFirstToken(rawArgs), cancellationToken).ConfigureAwait(false);
                return;

            case "lock":
                if (!await this.EnsureManagePermissionAsync(context, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await HandleLockAsync(context, service, effectiveLocalizer, args.Count >= 2 ? args[1].Trim() : null, cancellationToken).ConfigureAwait(false);
                return;

            case "win":
                if (!await this.EnsureManagePermissionAsync(context, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await HandleWinAsync(context, service, effectiveLocalizer, ExtractRemainderAfterFirstToken(rawArgs), cancellationToken).ConfigureAwait(false);
                return;

            case "cancel":
                if (!await this.EnsureManagePermissionAsync(context, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await HandleCancelAsync(context, service, effectiveLocalizer, args.Count >= 2 ? args[1].Trim() : null, cancellationToken).ConfigureAwait(false);
                return;

            default:
                await HandlePlaceBetAsync(context, service, effectiveLocalizer, args, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Handles <c>!bet</c> and <c>!bet status [slug]</c>.
    /// </summary>
    private static async ValueTask HandleStatusAsync(
        BuiltInCommandContext context,
        IBettingService service,
        IStreamActionsLocalizer? localizer,
        string? slug,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;
        WorkspaceBettingPool? pool = !string.IsNullOrWhiteSpace(slug)
            ? await service.GetPoolBySlugAsync(workspaceId, slug, includeDetails: true, cancellationToken).ConfigureAwait(false)
            : await service.GetActivePoolAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);

        if (pool is null)
        {
            await SendReplyAsync(context, localizer, "betNoActivePool", _fallbackNoActivePool, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        BettingPoolSummary summary = BettingService.BuildPoolSummary(pool);
        string optionsText = string.Join(
            ", ",
            summary.Options.Select(static o => string.Create(
                CultureInfo.InvariantCulture,
                $"#{o.OptionNumber} {o.Label} ({o.WinToBetRatio:0.##}x)")));

        await SendReplyAsync(
            context,
            localizer,
            "betStatus",
            _fallbackStatus,
            [
                summary.Title,
                summary.Slug,
                summary.Status.ToString(),
                optionsText,
                summary.TotalPoolPoints.ToString(CultureInfo.InvariantCulture),
                summary.TotalWagers.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bet open &lt;title&gt; | &lt;opt1&gt; | &lt;opt2&gt; [| &lt;optN&gt;...]</c>.
    /// </summary>
    private static async ValueTask HandleOpenAsync(
        BuiltInCommandContext context,
        IBettingService service,
        IStreamActionsLocalizer? localizer,
        string remainder,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(remainder))
        {
            await SendReplyAsync(context, localizer, "betUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string[] segments = remainder.Contains('|', StringComparison.Ordinal)
            ? [.. remainder.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
            : remainder.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments.Length < 3)
        {
            await SendReplyAsync(context, localizer, "betUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string title = segments[0];
        List<BettingOptionDraft> options = [.. segments.Skip(1).Select(static label => new BettingOptionDraft(label))];

        try
        {
            WorkspaceBettingPool created = await service.OpenPoolAsync(
                new BettingPoolCreateRequest(
                    WorkspaceId: context.Invocation.WorkspaceId,
                    Title: title,
                    Options: options),
                cancellationToken).ConfigureAwait(false);

            string optionSummary = string.Join(
                ", ",
                created.Options.OrderBy(static o => o.OptionNumber).Select(static o => $"#{o.OptionNumber} {o.Label}"));

            await SendReplyAsync(
                context,
                localizer,
                "betOpened",
                _fallbackOpened,
                [created.Title, created.Slug, optionSummary],
                cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            await SendReplyAsync(context, localizer, "betActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles <c>!bet lock [slug]</c>.
    /// </summary>
    private static async ValueTask HandleLockAsync(
        BuiltInCommandContext context,
        IBettingService service,
        IStreamActionsLocalizer? localizer,
        string? slug,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;
        WorkspaceBettingPool? target = !string.IsNullOrWhiteSpace(slug)
            ? await service.GetPoolBySlugAsync(workspaceId, slug, includeDetails: false, cancellationToken).ConfigureAwait(false)
            : await service.GetActivePoolAsync(workspaceId, includeDetails: false, cancellationToken).ConfigureAwait(false);

        if (target is null)
        {
            await SendReplyAsync(context, localizer, "betNoActivePool", _fallbackNoActivePool, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            WorkspaceBettingPool locked = await service.LockPoolAsync(workspaceId, target.Id, cancellationToken).ConfigureAwait(false);
            await SendReplyAsync(context, localizer, "betLocked", _fallbackLocked, [locked.Title, locked.Slug], cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            await SendReplyAsync(context, localizer, "betActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles <c>!bet win &lt;option&gt;</c>.
    /// </summary>
    private static async ValueTask HandleWinAsync(
        BuiltInCommandContext context,
        IBettingService service,
        IStreamActionsLocalizer? localizer,
        string optionInput,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(optionInput))
        {
            await SendReplyAsync(context, localizer, "betUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        WorkspaceBettingPool? target = await service.GetActivePoolAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            await SendReplyAsync(context, localizer, "betNoActivePool", _fallbackNoActivePool, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        BettingResolveResult result = await service
            .ResolvePoolByInputAsync(workspaceId, target.Id, optionInput.Trim(), cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded || result.WinningOption is null || result.Pool is null)
        {
            await SendReplyAsync(
                context,
                localizer,
                "betActionFailed",
                "{sender}, {1}",
                [FormatFailureReason(result.FailureReason)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendReplyAsync(
            context,
            localizer,
            "betResolved",
            _fallbackResolved,
            [
                result.Pool.Title,
                result.WinningOption.OptionNumber.ToString(CultureInfo.InvariantCulture),
                result.WinningOption.Label,
                result.TotalPaidOutPoints.ToString(CultureInfo.InvariantCulture),
                result.WinnerCount.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bet cancel [slug]</c>.
    /// </summary>
    private static async ValueTask HandleCancelAsync(
        BuiltInCommandContext context,
        IBettingService service,
        IStreamActionsLocalizer? localizer,
        string? slug,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;
        WorkspaceBettingPool? target = !string.IsNullOrWhiteSpace(slug)
            ? await service.GetPoolBySlugAsync(workspaceId, slug, includeDetails: false, cancellationToken).ConfigureAwait(false)
            : await service.GetActivePoolAsync(workspaceId, includeDetails: false, cancellationToken).ConfigureAwait(false);

        if (target is null)
        {
            await SendReplyAsync(context, localizer, "betNoActivePool", _fallbackNoActivePool, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            BettingCancelResult cancelResult = await service.CancelAndRefundPoolAsync(workspaceId, target.Id, cancellationToken).ConfigureAwait(false);
            await SendReplyAsync(
                context,
                localizer,
                "betCanceled",
                _fallbackCanceled,
                [
                    cancelResult.Pool.Title,
                    cancelResult.Pool.Slug,
                    cancelResult.TotalPointsRefunded.ToString(CultureInfo.InvariantCulture),
                    cancelResult.RefundedCount.ToString(CultureInfo.InvariantCulture),
                ],
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            await SendReplyAsync(context, localizer, "betActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles <c>!bet &lt;option&gt; &lt;amount|all|half|25%&gt;</c>.
    /// </summary>
    private static async ValueTask HandlePlaceBetAsync(
        BuiltInCommandContext context,
        IBettingService service,
        IStreamActionsLocalizer? localizer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        if (args.Count < 2)
        {
            await SendReplyAsync(context, localizer, "betUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string amountInput = args[^1].Trim();
        string optionInput = string.Join(' ', args.Take(args.Count - 1)).Trim();

        if (string.IsNullOrWhiteSpace(optionInput) || string.IsNullOrWhiteSpace(amountInput))
        {
            await SendReplyAsync(context, localizer, "betUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string senderId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

        BettingPlaceBetResult result = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(
                WorkspaceId: context.Invocation.WorkspaceId,
                OptionInput: optionInput,
                AmountInput: amountInput,
                PlatformId: context.Invocation.PlatformId,
                PlatformUserId: senderId,
                DisplayName: context.Invocation.Sender.DisplayName),
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.Option is null || result.Pool is null)
        {
            await SendReplyAsync(
                context,
                localizer,
                "betFailed",
                _fallbackBetFailed,
                [FormatFailureReason(result.FailureReason)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendReplyAsync(
            context,
            localizer,
            "betPlaced",
            _fallbackBetPlaced,
            [
                result.AmountPoints.ToString(CultureInfo.InvariantCulture),
                result.Option.OptionNumber.ToString(CultureInfo.InvariantCulture),
                result.Option.Label,
                result.Pool.Title,
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks whether the invoking actor holds <see cref="BettingPlugin.UiBettingManagePermissionKey"/>, rejecting the context on denial.
    /// </summary>
    private async ValueTask<bool> EnsureManagePermissionAsync(
        BuiltInCommandContext context,
        CancellationToken cancellationToken)
    {
        if (await this.CanManageBettingAsync(context, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        context.Result = CommandDispatchResult.Rejected(
            CommandDispatchStatus.PermissionDenied,
            context.MatchedTrigger,
            "You do not have permission to manage betting pools.");
        return false;
    }

    /// <summary>
    /// Evaluates <see cref="BettingPlugin.UiBettingManagePermissionKey"/> for the invoking actor.
    /// </summary>
    private async ValueTask<bool> CanManageBettingAsync(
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
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, BettingPlugin.UiBettingManagePermissionKey, cancellationToken)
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
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, BettingPlugin.UiBettingManagePermissionKey, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Maps machine-readable betting failure codes to user-friendly explanations.
    /// </summary>
    internal static string FormatFailureReason(string? reason) => reason switch
    {
        "pool_not_found" => "no active betting pool found",
        "pool_not_open" => "betting is closed for this pool",
        "pool_already_finalized" => "the betting pool has already been finalized",
        "invalid_option" => "unknown betting option",
        "invalid_amount" => "invalid bet amount",
        "insufficient_points" => "insufficient loyalty points",
        "bet_below_minimum" => "bet is below the pool minimum",
        "bet_above_maximum" => "bet exceeds the pool maximum",
        "already_bet" => "you already placed a wager on this pool",
        "loyalty_store_unavailable" => "loyalty points store is unavailable",
        null => "bet rejected",
        _ => reason,
    };

    /// <summary>
    /// Extracts the trimmed substring following the first whitespace-delimited token in <paramref name="rawText"/>.
    /// </summary>
    private static string ExtractRemainderAfterFirstToken(string rawText)
    {
        for (int i = 0; i < rawText.Length; i++)
        {
            if (char.IsWhiteSpace(rawText[i]))
            {
                return rawText[(i + 1)..].Trim();
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Resolves a localized response template from the <c>betting</c> module and sends it via <paramref name="context"/>.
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
                    _bettingModuleName,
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

