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

namespace StreamActions.Core.Polls;

/// <summary>
/// Implements the built-in <c>!poll [slug] &lt;open|lock|unlock|close|results|primary&gt;</c> and
/// <c>!bot poll</c> command (<c>bot.poll</c>) for viewing results and managing poll lifecycles.
/// </summary>
[Command(
    "poll",
    Aliases = ["polls"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "View results or manage multi-instance workspace polls.")]
public sealed class PollCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name for poll responses.
    /// </summary>
    private const string _pollsModuleName = "polls";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!poll</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["poll"];

    /// <summary>
    /// Set of recognized poll sub-command action verbs.
    /// </summary>
    private static readonly HashSet<string> _knownActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "open",
        "lock",
        "unlock",
        "close",
        "results",
        "primary",
    };

    /// <summary>
    /// Fallback English message when the poll service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, polls are currently unavailable.";

    /// <summary>
    /// Fallback English message when no active primary poll exists.
    /// </summary>
    private const string _fallbackNoPrimary = "{sender}, there is no active primary poll right now.";

    /// <summary>
    /// Fallback English message when a poll slug is not found.
    /// </summary>
    private const string _fallbackNotFound = "{sender}, poll '{1}' was not found.";

    /// <summary>
    /// Fallback English status summary for bare <c>!poll</c> or <c>!poll &lt;slug&gt;</c>.
    /// </summary>
    private const string _fallbackStatus = "{sender}, poll '{1}' ({2}) is {3}: {4}";

    /// <summary>
    /// Fallback English confirmation when a poll is opened.
    /// </summary>
    private const string _fallbackOpened = "{sender}, poll '{1}' ({2}) is now open.";

    /// <summary>
    /// Fallback English confirmation when a poll is locked.
    /// </summary>
    private const string _fallbackLocked = "{sender}, poll '{1}' ({2}) is now locked.";

    /// <summary>
    /// Fallback English confirmation when a poll is unlocked.
    /// </summary>
    private const string _fallbackUnlocked = "{sender}, poll '{1}' ({2}) is now unlocked and open.";

    /// <summary>
    /// Fallback English confirmation when a poll is closed.
    /// </summary>
    private const string _fallbackClosed = "{sender}, poll '{1}' ({2}) is now closed.";

    /// <summary>
    /// Fallback English confirmation when a poll is promoted to primary.
    /// </summary>
    private const string _fallbackPrimaryChanged = "{sender}, poll '{1}' ({2}) is now the primary poll.";

    /// <summary>
    /// Fallback English response displaying visible poll results.
    /// </summary>
    private const string _fallbackResults = "{sender}, poll '{1}' ({2} votes): {3}";

    /// <summary>
    /// Fallback English response when results are currently hidden under <see cref="PollResultsVisibility"/>.
    /// </summary>
    private const string _fallbackResultsHidden = "{sender}, results for poll '{1}' are currently hidden.";

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !poll [slug] <open|lock|unlock|close|results|primary>";

    /// <summary>
    /// Optional poll service.
    /// </summary>
    private readonly IPollService? _pollService;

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
    /// Initializes a new instance of the <see cref="PollCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="pollService">Optional poll service.</param>
    /// <param name="scopeFactory">Optional DI scope factory for permission evaluation.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public PollCommandHandler(
        IPollService? pollService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(pollService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PollCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="pollService">Optional poll service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional explicit permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal PollCommandHandler(
        IPollService? pollService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._pollService = pollService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.poll";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "poll";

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
        IPollService? service = this._pollService
            ?? (context.Services?.GetService(typeof(IPollService)) as IPollService);

        if (service is null)
        {
            await SendReplyAsync(context, effectiveLocalizer, "pollUnavailable", _fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        IReadOnlyList<string> args = context.Arguments;

        if (args.Count == 0 || string.IsNullOrWhiteSpace(args[0]))
        {
            WorkspacePoll? primary = await service.GetPrimaryActiveAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (primary is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "pollNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }

            await SendStatusReplyAsync(context, effectiveLocalizer, primary, cancellationToken).ConfigureAwait(false);
            return;
        }

        string firstToken = args[0].Trim();
        string? explicitSlug = null;
        string? action = null;

        if (_knownActions.Contains(firstToken))
        {
            action = firstToken.ToLowerInvariant();
            if (args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]))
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
                    await SendReplyAsync(context, effectiveLocalizer, "pollUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                action = secondToken.ToLowerInvariant();
            }
        }

        WorkspacePoll? targetPoll;
        if (explicitSlug is not null)
        {
            targetPoll = await service.GetBySlugAsync(workspaceId, explicitSlug, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (targetPoll is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "pollNotFound", _fallbackNotFound, [explicitSlug], cancellationToken).ConfigureAwait(false);
                return;
            }
        }
        else
        {
            targetPoll = await service.GetPrimaryActiveAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (targetPoll is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "pollNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (action is null)
        {
            await SendStatusReplyAsync(context, effectiveLocalizer, targetPoll, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.Equals(action, "results", StringComparison.Ordinal))
        {
            await HandleResultsAsync(context, service, effectiveLocalizer, targetPoll, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!await this.CanManagePollsAsync(context, cancellationToken).ConfigureAwait(false))
        {
            context.Result = CommandDispatchResult.Rejected(
                CommandDispatchStatus.PermissionDenied,
                context.MatchedTrigger,
                "You do not have permission to manage workspace polls.");
            return;
        }

        await ExecuteManagementActionAsync(
            context,
            service,
            effectiveLocalizer,
            targetPoll,
            action,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes poll management actions (<c>open</c>, <c>lock</c>, <c>unlock</c>, <c>close</c>, <c>primary</c>).
    /// </summary>
    private static async ValueTask ExecuteManagementActionAsync(
        BuiltInCommandContext context,
        IPollService service,
        IStreamActionsLocalizer? localizer,
        WorkspacePoll poll,
        string action,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;

        switch (action)
        {
            case "open":
                try
                {
                    WorkspacePoll opened = await service.OpenAsync(workspaceId, poll.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "pollOpened", _fallbackOpened, [opened.Title, opened.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "pollActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "lock":
                try
                {
                    WorkspacePoll locked = await service.LockAsync(workspaceId, poll.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "pollLocked", _fallbackLocked, [locked.Title, locked.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "pollActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "unlock":
                try
                {
                    WorkspacePoll unlocked = await service.UnlockAsync(workspaceId, poll.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "pollUnlocked", _fallbackUnlocked, [unlocked.Title, unlocked.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "pollActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "close":
                try
                {
                    WorkspacePoll closed = await service.CloseAsync(workspaceId, poll.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "pollClosed", _fallbackClosed, [closed.Title, closed.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "pollActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "primary":
                try
                {
                    WorkspacePoll promoted = await service.SetPrimaryAsync(workspaceId, poll.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "pollPrimaryChanged", _fallbackPrimaryChanged, [promoted.Title, promoted.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "pollActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            default:
                await SendReplyAsync(context, localizer, "pollUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Handles <c>!poll [slug] results</c>, respecting <see cref="PollResultsVisibility"/>.
    /// </summary>
    private static async ValueTask HandleResultsAsync(
        BuiltInCommandContext context,
        IPollService service,
        IStreamActionsLocalizer? localizer,
        WorkspacePoll poll,
        CancellationToken cancellationToken)
    {
        string senderId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

        PollResultsSnapshot? results = await service.GetPollResultsAsync(
            context.Invocation.WorkspaceId,
            poll.Id,
            includeHiddenResults: false,
            platformId: context.Invocation.PlatformId,
            platformUserId: senderId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (results is null)
        {
            await SendReplyAsync(context, localizer, "pollNotFound", _fallbackNotFound, [poll.Slug], cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!results.ResultsVisible)
        {
            await SendReplyAsync(context, localizer, "pollResultsHidden", _fallbackResultsHidden, [results.Title], cancellationToken).ConfigureAwait(false);
            return;
        }

        string breakdown = string.Join(
            ", ",
            results.Options.Select(static o => string.Create(
                CultureInfo.InvariantCulture,
                $"#{o.OptionNumber} {o.Label} ({o.VoteCount}, {o.VotePercent:0.#}%)")));

        await SendReplyAsync(
            context,
            localizer,
            "pollResults",
            _fallbackResults,
            [
                results.Title,
                results.TotalVotes.ToString(CultureInfo.InvariantCulture),
                breakdown,
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks whether the invoking actor holds <see cref="PollsPlugin.UiPollsManagePermissionKey"/>.
    /// </summary>
    private async ValueTask<bool> CanManagePollsAsync(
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
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, PollsPlugin.UiPollsManagePermissionKey, cancellationToken)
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
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, PollsPlugin.UiPollsManagePermissionKey, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Sends a summary status reply for <paramref name="poll"/> listing its options.
    /// </summary>
    private static ValueTask SendStatusReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        WorkspacePoll poll,
        CancellationToken cancellationToken)
    {
        string optionSummary = string.Join(
            ", ",
            poll.Options.OrderBy(static o => o.OptionNumber).Select(static o => $"#{o.OptionNumber} {o.Label}"));

        return SendReplyAsync(
            context,
            localizer,
            "pollStatus",
            _fallbackStatus,
            [
                poll.Title,
                poll.Slug,
                poll.Status.ToString(),
                optionSummary,
            ],
            cancellationToken);
    }

    /// <summary>
    /// Resolves a localized response template from the <c>polls</c> module and sends it via <paramref name="context"/>.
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
                    _pollsModuleName,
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
