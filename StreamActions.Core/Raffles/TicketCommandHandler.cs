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
using StreamActions.Core.Entities.Features;
using System.Globalization;

namespace StreamActions.Core.Raffles;

/// <summary>
/// Implements the built-in <c>!ticket [count]</c> and <c>!ticket &lt;slug&gt; [count]</c>
/// command (<c>bot.ticket</c>) allowing viewers to purchase or claim raffle entries.
/// </summary>
[Command(
    "ticket",
    Aliases = ["tickets"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Purchase or claim entry tickets in the active primary raffle or a specified workspace raffle.")]
public sealed class TicketCommandHandler(
    IRaffleService? raffleService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name for raffle responses.
    /// </summary>
    private const string _rafflesModuleName = "raffles";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!ticket</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["ticket"];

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
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !ticket [count] or !ticket <slug> [count]";

    /// <summary>
    /// Optional raffle service.
    /// </summary>
    private readonly IRaffleService? _raffleService = raffleService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.ticket";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "ticket";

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
        IRaffleService? service = this._raffleService
            ?? (context.Services?.GetService(typeof(IRaffleService)) as IRaffleService);

        if (service is null)
        {
            await SendReplyAsync(context, effectiveLocalizer, "raffleUnavailable", _fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        IReadOnlyList<string> args = context.Arguments;
        string? explicitSlug = null;
        int requestedCount = 1;

        if (args.Count >= 1 && !string.IsNullOrWhiteSpace(args[0]))
        {
            string first = args[0].Trim();
            if (int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCount))
            {
                if (parsedCount < 1)
                {
                    await SendReplyAsync(context, effectiveLocalizer, "ticketUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                requestedCount = parsedCount;
            }
            else
            {
                explicitSlug = first;
                if (args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]))
                {
                    if (!int.TryParse(args[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int secondCount) || secondCount < 1)
                    {
                        await SendReplyAsync(context, effectiveLocalizer, "ticketUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    requestedCount = secondCount;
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

        await RaffleCommandHandler.ExecuteEnterAsync(
            context,
            service,
            effectiveLocalizer,
            targetRaffle,
            requestedCount,
            cancellationToken).ConfigureAwait(false);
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

