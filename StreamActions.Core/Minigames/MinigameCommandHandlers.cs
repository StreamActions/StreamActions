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

using StreamActions.Core.Commands;
using System.Globalization;

namespace StreamActions.Core.Minigames;

/// <summary>
/// Shared helper utilities for minigame chat command handlers.
/// </summary>
internal static class MinigameCommandHelper
{
    /// <summary>
    /// Localization module name for minigame responses.
    /// </summary>
    internal const string _moduleName = "minigames";

    /// <summary>
    /// Resolves the sender's normalized platform user identifier from <paramref name="context"/>.
    /// </summary>
    internal static string GetSenderUserId(BuiltInCommandContext context) =>
        !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

    /// <summary>
    /// Resolves a localized response template from the <c>minigames</c> module and sends it via <paramref name="context"/>.
    /// </summary>
    internal static async ValueTask SendReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? explicitLocalizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        IStreamActionsLocalizer? localizer = explicitLocalizer ?? context.Localizer;
        string? template = null;
        if (localizer is not null)
        {
            template = await localizer
                .GetResponseTemplateAsync(
                    context.Invocation.WorkspaceId,
                    _moduleName,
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

    /// <summary>
    /// Sends a standardized minigame failure reply (disabled, cooldown, insufficient points, etc.).
    /// </summary>
    internal static ValueTask SendFailureReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? explicitLocalizer,
        string? failureReason,
        int cooldownRemainingSeconds,
        CancellationToken cancellationToken) =>
        failureReason switch
        {
            "minigames_disabled" => SendReplyAsync(
                context,
                explicitLocalizer,
                "minigamesDisabled",
                "{sender}, minigames are currently disabled.",
                [],
                cancellationToken),
            "cooldown_active" => SendReplyAsync(
                context,
                explicitLocalizer,
                "cooldownActive",
                "{sender}, please wait {1}s before playing again.",
                [cooldownRemainingSeconds.ToString(CultureInfo.InvariantCulture)],
                cancellationToken),
            "insufficient_points" => SendReplyAsync(
                context,
                explicitLocalizer,
                "insufficientPoints",
                "{sender}, you do not have enough loyalty points for that.",
                [],
                cancellationToken),
            "already_joined" => SendReplyAsync(
                context,
                explicitLocalizer,
                "adventureAlreadyJoined",
                "{sender}, you have already joined the current adventure.",
                [],
                cancellationToken),
            "bet_below_minimum" => SendReplyAsync(
                context,
                explicitLocalizer,
                "adventureBetTooLow",
                "{sender}, your adventure wager is below the minimum.",
                [],
                cancellationToken),
            "bet_above_maximum" => SendReplyAsync(
                context,
                explicitLocalizer,
                "adventureBetTooHigh",
                "{sender}, your adventure wager exceeds the maximum.",
                [],
                cancellationToken),
            null => SendReplyAsync(
                context,
                explicitLocalizer,
                "minigameFailed",
                "{sender}, could not run minigame: {1}.",
                ["error"],
                cancellationToken),
            _ => SendReplyAsync(
                context,
                explicitLocalizer,
                "minigameFailed",
                "{sender}, could not run minigame: {1}.",
                [failureReason],
                cancellationToken),
        };
}

/// <summary>
/// Implements the built-in <c>!roll</c> / <c>!bot roll</c> command (<c>bot.roll</c>).
/// </summary>
[Command(
    "roll",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Roll two dice for a chance at a doubles bonus.")]
public sealed class RollCommandHandler(
    IMinigameService? minigameService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!roll</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["roll"];

    /// <summary>
    /// Optional minigame service.
    /// </summary>
    private readonly IMinigameService? _minigameService = minigameService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.roll";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "roll";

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

        IMinigameService? service = this._minigameService
            ?? (context.Services?.GetService(typeof(IMinigameService)) as IMinigameService);

        if (service is null)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "minigamesUnavailable",
                "{sender}, minigames are currently unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        MinigameRollResult result = await service.PlayRollAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            MinigameCommandHelper.GetSenderUserId(context),
            context.Invocation.Sender.DisplayName,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await MinigameCommandHelper.SendFailureReplyAsync(
                context,
                this._localizer,
                result.FailureReason,
                result.CooldownRemainingSeconds,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.IsDoubles)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "rollDoubles",
                "{sender} rolled {1} and {2} (Total: {3}) — DOUBLES! Won {4} bonus points!",
                [
                    result.Die1.ToString(CultureInfo.InvariantCulture),
                    result.Die2.ToString(CultureInfo.InvariantCulture),
                    result.Total.ToString(CultureInfo.InvariantCulture),
                    result.PayoutPoints.ToString(CultureInfo.InvariantCulture),
                ],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await MinigameCommandHelper.SendReplyAsync(
            context,
            this._localizer,
            "rollResult",
            "{sender} rolled {1} and {2} (Total: {3}).",
            [
                result.Die1.ToString(CultureInfo.InvariantCulture),
                result.Die2.ToString(CultureInfo.InvariantCulture),
                result.Total.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements the built-in <c>!slot</c> / <c>!bot slot</c> command (<c>bot.slot</c>).
/// </summary>
[Command(
    "slot",
    Aliases = ["slots"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Spin the 3-reel slot machine for pair and jackpot payouts.")]
public sealed class SlotCommandHandler(
    IMinigameService? minigameService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!slot</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["slot"];

    /// <summary>
    /// Optional minigame service.
    /// </summary>
    private readonly IMinigameService? _minigameService = minigameService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.slot";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "slot";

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

        IMinigameService? service = this._minigameService
            ?? (context.Services?.GetService(typeof(IMinigameService)) as IMinigameService);

        if (service is null)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "minigamesUnavailable",
                "{sender}, minigames are currently unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        MinigameSlotResult result = await service.PlaySlotAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            MinigameCommandHelper.GetSenderUserId(context),
            context.Invocation.Sender.DisplayName,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.Reels is null)
        {
            await MinigameCommandHelper.SendFailureReplyAsync(
                context,
                this._localizer,
                result.FailureReason,
                result.CooldownRemainingSeconds,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string reelText = string.Join(" | ", result.Reels);
        if (result.IsJackpot)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "slotJackpot",
                "{sender} spun [ {1} ] — JACKPOT! Won {2} points!",
                [reelText, result.PayoutPoints.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.IsPair)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "slotPair",
                "{sender} spun [ {1} ] — Pair! Won {2} points!",
                [reelText, result.PayoutPoints.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await MinigameCommandHelper.SendReplyAsync(
            context,
            this._localizer,
            "slotMiss",
            "{sender} spun [ {1} ] — Better luck next time!",
            [reelText],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements the built-in <c>!roulette</c> / <c>!bot roulette</c> command (<c>bot.roulette</c>).
/// </summary>
[Command(
    "roulette",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Test your luck in roulette for survival points.")]
public sealed class RouletteCommandHandler(
    IMinigameService? minigameService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!roulette</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["roulette"];

    /// <summary>
    /// Optional minigame service.
    /// </summary>
    private readonly IMinigameService? _minigameService = minigameService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.roulette";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "roulette";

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

        IMinigameService? service = this._minigameService
            ?? (context.Services?.GetService(typeof(IMinigameService)) as IMinigameService);

        if (service is null)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "minigamesUnavailable",
                "{sender}, minigames are currently unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        MinigameRouletteResult result = await service.PlayRouletteAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            MinigameCommandHelper.GetSenderUserId(context),
            context.Invocation.Sender.DisplayName,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await MinigameCommandHelper.SendFailureReplyAsync(
                context,
                this._localizer,
                result.FailureReason,
                result.CooldownRemainingSeconds,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.Eliminated)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "rouletteEliminated",
                "BANG! {sender} was eliminated by roulette!",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await MinigameCommandHelper.SendReplyAsync(
            context,
            this._localizer,
            "rouletteSurvived",
            "*click* {sender} survived roulette and earned {1} points!",
            [result.RewardPoints.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements the built-in <c>!8ball &lt;question&gt;</c> / <c>!bot 8ball</c> command (<c>bot.8ball</c>).
/// </summary>
[Command(
    "8ball",
    Aliases = ["eightball"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Ask the Magic 8-Ball a yes/no question.")]
public sealed class EightBallCommandHandler(
    IMinigameService? minigameService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!8ball</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["8ball"];

    /// <summary>
    /// Optional minigame service.
    /// </summary>
    private readonly IMinigameService? _minigameService = minigameService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.8ball";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "8ball";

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

        IMinigameService? service = this._minigameService
            ?? (context.Services?.GetService(typeof(IMinigameService)) as IMinigameService);

        if (service is null)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "minigamesUnavailable",
                "{sender}, minigames are currently unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string question = !string.IsNullOrWhiteSpace(context.RawArguments)
            ? context.RawArguments.Trim()
            : string.Join(' ', context.Arguments).Trim();

        if (string.IsNullOrWhiteSpace(question))
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "eightBallUsage",
                "{sender}, usage: !8ball <question>",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        MinigameEightBallResult result = await service.PlayEightBallAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            MinigameCommandHelper.GetSenderUserId(context),
            context.Invocation.Sender.DisplayName,
            question,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await MinigameCommandHelper.SendFailureReplyAsync(
                context,
                this._localizer,
                result.FailureReason,
                result.CooldownRemainingSeconds,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await MinigameCommandHelper.SendReplyAsync(
            context,
            this._localizer,
            "eightBallReply",
            "{sender}, Magic 8-Ball says: {1}",
            [result.Answer ?? string.Empty],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements the built-in <c>!adventure &lt;points&gt;</c> / <c>!bot adventure</c> command (<c>bot.adventure</c>).
/// </summary>
[Command(
    "adventure",
    Aliases = ["heist"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Start or join a multiplayer chat adventure by wagering loyalty points.")]
public sealed class AdventureCommandHandler(
    IMinigameService? minigameService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!adventure</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["adventure"];

    /// <summary>
    /// Optional minigame service.
    /// </summary>
    private readonly IMinigameService? _minigameService = minigameService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.adventure";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "adventure";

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

        IMinigameService? service = this._minigameService
            ?? (context.Services?.GetService(typeof(IMinigameService)) as IMinigameService);

        if (service is null)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "minigamesUnavailable",
                "{sender}, minigames are currently unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Arguments.Count == 0
            || !long.TryParse(context.Arguments[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long wagerPoints))
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "adventureUsage",
                "{sender}, usage: !adventure <points>",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        MinigameAdventureJoinResult result = await service.JoinOrStartAdventureAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            MinigameCommandHelper.GetSenderUserId(context),
            context.Invocation.Sender.DisplayName,
            wagerPoints,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await MinigameCommandHelper.SendFailureReplyAsync(
                context,
                this._localizer,
                result.FailureReason,
                result.CooldownRemainingSeconds,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.StartedNewLobby)
        {
            await MinigameCommandHelper.SendReplyAsync(
                context,
                this._localizer,
                "adventureStarted",
                "{sender} started a multiplayer adventure with {1} points! Type !adventure <points> to join ({2} adventurer(s) ready).",
                [
                    result.WagerPoints.ToString(CultureInfo.InvariantCulture),
                    result.ParticipantCount.ToString(CultureInfo.InvariantCulture),
                ],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await MinigameCommandHelper.SendReplyAsync(
            context,
            this._localizer,
            "adventureJoined",
            "{sender} joined the adventure with {1} points ({2} adventurer(s) in party)!",
            [
                result.WagerPoints.ToString(CultureInfo.InvariantCulture),
                result.ParticipantCount.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }
}

