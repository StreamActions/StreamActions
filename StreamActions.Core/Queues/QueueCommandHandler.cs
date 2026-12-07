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
using StreamActions.Core.Loyalty;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Queues;

/// <summary>
/// Implements the built-in <c>!queue [slug] &lt;action&gt;</c> and <c>!bot queue</c> command (<c>bot.queue</c>)
/// supporting <c>open</c>, <c>lock</c>, <c>unlock</c>, <c>close</c>, <c>join</c>, <c>leave</c>, <c>list</c>,
/// <c>position</c>, <c>pick</c>, <c>next</c>, and <c>clear</c>, with bare <c>!queue</c> targeting the active primary queue.
/// </summary>
[Command(
    "queue",
    Aliases = ["queues"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Join, view, or manage multi-instance viewer queues.")]
public sealed class QueueCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name for queue responses.
    /// </summary>
    private const string _queuesModuleName = "queues";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!queue</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["queue"];

    /// <summary>
    /// Set of recognized queue sub-command action verbs.
    /// </summary>
    private static readonly HashSet<string> _knownActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "open",
        "lock",
        "unlock",
        "close",
        "join",
        "leave",
        "list",
        "position",
        "pos",
        "pick",
        "next",
        "clear",
    };

    /// <summary>
    /// Fallback English message when the queue service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, viewer queues are currently unavailable.";

    /// <summary>
    /// Fallback English message when no active primary queue exists.
    /// </summary>
    private const string _fallbackNoPrimary = "{sender}, there is no active primary queue right now.";

    /// <summary>
    /// Fallback English message when a queue slug is not found.
    /// </summary>
    private const string _fallbackNotFound = "{sender}, queue '{1}' was not found.";

    /// <summary>
    /// Fallback English status summary for bare <c>!queue</c> or <c>!queue &lt;slug&gt;</c>.
    /// </summary>
    private const string _fallbackStatus = "{sender}, queue '{1}' ({2}) is {3} with {4} waiting.";

    /// <summary>
    /// Fallback English confirmation when a queue is opened.
    /// </summary>
    private const string _fallbackOpened = "{sender}, queue '{1}' ({2}) is now open.";

    /// <summary>
    /// Fallback English confirmation when a queue is locked.
    /// </summary>
    private const string _fallbackLocked = "{sender}, queue '{1}' ({2}) is now locked.";

    /// <summary>
    /// Fallback English confirmation when a queue is unlocked.
    /// </summary>
    private const string _fallbackUnlocked = "{sender}, queue '{1}' ({2}) is now unlocked and open.";

    /// <summary>
    /// Fallback English confirmation when a queue is closed.
    /// </summary>
    private const string _fallbackClosed = "{sender}, queue '{1}' ({2}) is now closed.";

    /// <summary>
    /// Fallback English confirmation when a viewer joins a queue.
    /// </summary>
    private const string _fallbackJoined = "{sender}, you joined queue '{1}' at position #{2}.";

    /// <summary>
    /// Fallback English failure notice when a viewer cannot join a queue.
    /// </summary>
    private const string _fallbackJoinFailed = "{sender}, could not join queue '{1}': {2}.";

    /// <summary>
    /// Fallback English confirmation when a viewer leaves a queue without refund.
    /// </summary>
    private const string _fallbackLeft = "{sender}, you left queue '{1}'.";

    /// <summary>
    /// Fallback English confirmation when a viewer leaves a queue with a points refund.
    /// </summary>
    private const string _fallbackLeftRefunded = "{sender}, you left queue '{1}' and were refunded {2} points.";

    /// <summary>
    /// Fallback English notice when a viewer tries to leave or check position while not waiting.
    /// </summary>
    private const string _fallbackNotWaiting = "{sender}, you are not currently waiting in queue '{1}'.";

    /// <summary>
    /// Fallback English response when a queue has no waiting entrants.
    /// </summary>
    private const string _fallbackListEmpty = "{sender}, queue '{1}' currently has no waiting viewers.";

    /// <summary>
    /// Fallback English response listing waiting entrants.
    /// </summary>
    private const string _fallbackList = "{sender}, queue '{1}' ({2} waiting): {3}";

    /// <summary>
    /// Fallback English response reporting the caller's queue position.
    /// </summary>
    private const string _fallbackPosition = "{sender}, you are #{1} of {2} waiting in queue '{3}'.";

    /// <summary>
    /// Fallback English response when picking entrants from a queue.
    /// </summary>
    private const string _fallbackPicked = "{sender}, picked from '{1}': {2}";

    /// <summary>
    /// Fallback English response when picking from an empty queue.
    /// </summary>
    private const string _fallbackPickEmpty = "{sender}, there are no waiting viewers to pick in queue '{1}'.";

    /// <summary>
    /// Fallback English response when clearing a queue.
    /// </summary>
    private const string _fallbackCleared = "{sender}, cleared {1} waiting viewer(s) from queue '{2}' (refunded {3} points).";

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !queue [slug] <open|lock|unlock|close|join|leave|list|position|pick [count]|next [count]|clear>";

    /// <summary>
    /// Optional viewer queue service.
    /// </summary>
    private readonly IViewerQueueService? _queueService;

    /// <summary>
    /// Optional viewer identity service for canonical profile resolution.
    /// </summary>
    private readonly IViewerIdentityService? _identityService;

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
    /// Initializes a new instance of the <see cref="QueueCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="queueService">Optional viewer queue service.</param>
    /// <param name="identityService">Optional viewer identity service.</param>
    /// <param name="scopeFactory">Optional DI scope factory for permission evaluation.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public QueueCommandHandler(
        IViewerQueueService? queueService = null,
        IViewerIdentityService? identityService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(queueService, identityService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="QueueCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="queueService">Optional viewer queue service.</param>
    /// <param name="identityService">Optional viewer identity service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional explicit permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal QueueCommandHandler(
        IViewerQueueService? queueService,
        IViewerIdentityService? identityService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._queueService = queueService;
        this._identityService = identityService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.queue";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "queue";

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
        IViewerQueueService? service = this._queueService
            ?? (context.Services?.GetService(typeof(IViewerQueueService)) as IViewerQueueService);

        if (service is null)
        {
            await SendReplyAsync(context, effectiveLocalizer, "queueUnavailable", _fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        IReadOnlyList<string> args = context.Arguments;

        if (args.Count == 0 || string.IsNullOrWhiteSpace(args[0]))
        {
            WorkspaceViewerQueue? primary = await service.GetPrimaryActiveAsync(workspaceId, includeEntries: true, cancellationToken).ConfigureAwait(false);
            if (primary is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "queueNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }

            await SendStatusReplyAsync(context, effectiveLocalizer, primary, cancellationToken).ConfigureAwait(false);
            return;
        }

        string firstToken = args[0].Trim();
        string? explicitSlug = null;
        string? action = null;
        int extraArgsStartIndex = 1;

        if (_knownActions.Contains(firstToken))
        {
            action = firstToken.ToLowerInvariant();
            if (string.Equals(action, "open", StringComparison.Ordinal) && args.Count >= 2 && !string.IsNullOrWhiteSpace(args[1]))
            {
                explicitSlug = args[1].Trim();
                extraArgsStartIndex = 2;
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
                    await SendReplyAsync(context, effectiveLocalizer, "queueUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                action = secondToken.ToLowerInvariant();
                extraArgsStartIndex = 2;
            }
        }

        WorkspaceViewerQueue? targetQueue;
        if (explicitSlug is not null)
        {
            targetQueue = await service.GetBySlugAsync(workspaceId, explicitSlug, includeEntries: true, cancellationToken).ConfigureAwait(false);
            if (targetQueue is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "queueNotFound", _fallbackNotFound, [explicitSlug], cancellationToken).ConfigureAwait(false);
                return;
            }
        }
        else
        {
            targetQueue = await service.GetPrimaryActiveAsync(workspaceId, includeEntries: true, cancellationToken).ConfigureAwait(false);
            if (targetQueue is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "queueNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (action is null)
        {
            await SendStatusReplyAsync(context, effectiveLocalizer, targetQueue, cancellationToken).ConfigureAwait(false);
            return;
        }

        switch (action)
        {
            case "open":
            case "lock":
            case "unlock":
            case "close":
            case "pick":
            case "next":
            case "clear":
                if (!await this.CanManageQueuesAsync(context, cancellationToken).ConfigureAwait(false))
                {
                    context.Result = CommandDispatchResult.Rejected(
                        CommandDispatchStatus.PermissionDenied,
                        context.MatchedTrigger,
                        "You do not have permission to manage viewer queues.");
                    return;
                }

                await ExecuteManagementActionAsync(
                    context,
                    service,
                    effectiveLocalizer,
                    targetQueue,
                    action,
                    args,
                    extraArgsStartIndex,
                    cancellationToken).ConfigureAwait(false);
                return;

            case "join":
                await HandleJoinAsync(context, service, effectiveLocalizer, targetQueue, args, extraArgsStartIndex, cancellationToken).ConfigureAwait(false);
                return;

            case "leave":
                await HandleLeaveAsync(context, service, effectiveLocalizer, targetQueue, cancellationToken).ConfigureAwait(false);
                return;

            case "list":
                await HandleListAsync(context, effectiveLocalizer, targetQueue, cancellationToken).ConfigureAwait(false);
                return;

            case "position":
            case "pos":
                await this.HandlePositionAsync(context, effectiveLocalizer, targetQueue, cancellationToken).ConfigureAwait(false);
                return;

            default:
                await SendReplyAsync(context, effectiveLocalizer, "queueUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Executes queue management actions (<c>open</c>, <c>lock</c>, <c>unlock</c>, <c>close</c>, <c>pick</c>, <c>next</c>, <c>clear</c>).
    /// </summary>
    private static async ValueTask ExecuteManagementActionAsync(
        BuiltInCommandContext context,
        IViewerQueueService service,
        IStreamActionsLocalizer? localizer,
        WorkspaceViewerQueue queue,
        string action,
        IReadOnlyList<string> args,
        int extraArgsStartIndex,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;

        switch (action)
        {
            case "open":
                try
                {
                    WorkspaceViewerQueue opened = await service.OpenAsync(workspaceId, queue.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "queueOpened", _fallbackOpened, [opened.Title, opened.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "queueActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "lock":
                try
                {
                    WorkspaceViewerQueue locked = await service.LockAsync(workspaceId, queue.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "queueLocked", _fallbackLocked, [locked.Title, locked.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "queueActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "unlock":
                try
                {
                    WorkspaceViewerQueue unlocked = await service.UnlockAsync(workspaceId, queue.Id, cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "queueUnlocked", _fallbackUnlocked, [unlocked.Title, unlocked.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "queueActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "close":
                try
                {
                    WorkspaceViewerQueue closed = await service.CloseAsync(workspaceId, queue.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await SendReplyAsync(context, localizer, "queueClosed", _fallbackClosed, [closed.Title, closed.Slug], cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex)
                {
                    await SendReplyAsync(context, localizer, "queueActionFailed", "{sender}, {1}", [ex.Message], cancellationToken).ConfigureAwait(false);
                }

                return;

            case "pick":
            case "next":
                int count = 1;
                if (args.Count > extraArgsStartIndex && !string.IsNullOrWhiteSpace(args[extraArgsStartIndex]))
                {
                    if (!int.TryParse(args[extraArgsStartIndex].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCount)
                        || parsedCount <= 0)
                    {
                        await SendReplyAsync(context, localizer, "queueUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    count = parsedCount;
                }

                ViewerQueuePickResult pickResult = await service.PickNextAsync(workspaceId, queue.Id, count, cancellationToken).ConfigureAwait(false);
                if (!pickResult.Succeeded)
                {
                    await SendReplyAsync(context, localizer, "queueActionFailed", "{sender}, {1}", [pickResult.FailureReason ?? "Queue cannot be picked."], cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (pickResult.Picked.Count == 0)
                {
                    await SendReplyAsync(context, localizer, "queuePickEmpty", _fallbackPickEmpty, [queue.Title], cancellationToken).ConfigureAwait(false);
                    return;
                }

                string names = string.Join(", ", pickResult.Picked.Select(static e => e.DisplayName));
                await SendReplyAsync(context, localizer, "queuePicked", _fallbackPicked, [queue.Title, names], cancellationToken).ConfigureAwait(false);
                return;

            case "clear":
                ViewerQueueClearResult clearResult = await service.ClearAsync(workspaceId, queue.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
                await SendReplyAsync(
                    context,
                    localizer,
                    "queueCleared",
                    _fallbackCleared,
                    [
                        clearResult.CanceledCount.ToString(CultureInfo.InvariantCulture),
                        queue.Title,
                        clearResult.TotalPointsRefunded.ToString(CultureInfo.InvariantCulture),
                    ],
                    cancellationToken).ConfigureAwait(false);
                return;
            default:
                break;
        }
    }

    /// <summary>
    /// Handles <c>!queue [slug] join [note...]</c>.
    /// </summary>
    private static async ValueTask HandleJoinAsync(
        BuiltInCommandContext context,
        IViewerQueueService service,
        IStreamActionsLocalizer? localizer,
        WorkspaceViewerQueue queue,
        IReadOnlyList<string> args,
        int extraArgsStartIndex,
        CancellationToken cancellationToken)
    {
        string senderId = ResolveSenderUserId(context);
        string? note = args.Count > extraArgsStartIndex
            ? string.Join(' ', args.Skip(extraArgsStartIndex)).Trim()
            : null;
        if (string.IsNullOrWhiteSpace(note))
        {
            note = null;
        }

        ViewerQueueJoinResult result = await service.JoinAsync(
            new ViewerQueueJoinRequest(
                WorkspaceId: context.Invocation.WorkspaceId,
                QueueId: queue.Id,
                PlatformId: context.Invocation.PlatformId,
                PlatformUserId: senderId,
                DisplayName: context.Invocation.Sender.DisplayName,
                Note: note,
                IsNonChatChannel: false,
                Designations: context.ActorIdentity.Designations),
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.Entry is null)
        {
            await SendReplyAsync(
                context,
                localizer,
                "queueJoinFailed",
                _fallbackJoinFailed,
                [queue.Title, FormatJoinFailureReason(result.FailureReason)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        int waitingPosition = result.Queue is null
            ? result.Entry.Position
            : result.Queue.Entries
                .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
                .OrderBy(static e => e.Position)
                .Select(static (e, index) => (e.Id, Index: index + 1))
                .FirstOrDefault(x => x.Id == result.Entry.Id)
                .Index;

        int displayPosition = waitingPosition > 0 ? waitingPosition : result.Entry.Position;
        await SendReplyAsync(
            context,
            localizer,
            "queueJoined",
            _fallbackJoined,
            [queue.Title, displayPosition.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!queue [slug] leave</c>.
    /// </summary>
    private static async ValueTask HandleLeaveAsync(
        BuiltInCommandContext context,
        IViewerQueueService service,
        IStreamActionsLocalizer? localizer,
        WorkspaceViewerQueue queue,
        CancellationToken cancellationToken)
    {
        string senderId = ResolveSenderUserId(context);
        ViewerQueueLeaveResult result = await service
            .LeaveAsync(context.Invocation.WorkspaceId, queue.Id, context.Invocation.PlatformId, senderId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            await SendReplyAsync(context, localizer, "queueNotWaiting", _fallbackNotWaiting, [queue.Title], cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.PointsRefunded && result.RefundedAmount > 0)
        {
            await SendReplyAsync(
                context,
                localizer,
                "queueLeftRefunded",
                _fallbackLeftRefunded,
                [queue.Title, result.RefundedAmount.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendReplyAsync(context, localizer, "queueLeft", _fallbackLeft, [queue.Title], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!queue [slug] list</c>.
    /// </summary>
    private static ValueTask HandleListAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        WorkspaceViewerQueue queue,
        CancellationToken cancellationToken)
    {
        List<WorkspaceViewerQueueEntry> waiting = [.. queue.Entries
            .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
            .OrderBy(static e => e.Position)];

        if (waiting.Count == 0)
        {
            return SendReplyAsync(context, localizer, "queueListEmpty", _fallbackListEmpty, [queue.Title], cancellationToken);
        }

        const int maxShown = 10;
        List<string> labels = new(Math.Min(waiting.Count, maxShown));
        for (int i = 0; i < Math.Min(waiting.Count, maxShown); i++)
        {
            labels.Add($"{i + 1}. {waiting[i].DisplayName}");
        }

        string formattedList = waiting.Count > maxShown
            ? $"{string.Join(", ", labels)} (+{waiting.Count - maxShown} more)"
            : string.Join(", ", labels);

        return SendReplyAsync(
            context,
            localizer,
            "queueList",
            _fallbackList,
            [queue.Title, waiting.Count.ToString(CultureInfo.InvariantCulture), formattedList],
            cancellationToken);
    }

    /// <summary>
    /// Handles <c>!queue [slug] position</c>.
    /// </summary>
    private async ValueTask HandlePositionAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        WorkspaceViewerQueue queue,
        CancellationToken cancellationToken)
    {
        string senderId = ResolveSenderUserId(context);
        Guid? canonicalProfileId = null;

        IViewerIdentityService? identityService = this._identityService
            ?? (context.Services?.GetService(typeof(IViewerIdentityService)) as IViewerIdentityService);
        if (identityService is not null)
        {
            canonicalProfileId = await identityService
                .ResolveProfileIdAsync(context.Invocation.WorkspaceId, context.Invocation.PlatformId, senderId, cancellationToken)
                .ConfigureAwait(false);
        }

        List<WorkspaceViewerQueueEntry> waiting = [.. queue.Entries
            .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
            .OrderBy(static e => e.Position)];

        int index = waiting.FindIndex(entry =>
            (canonicalProfileId.HasValue && entry.ViewerProfileId == canonicalProfileId.Value)
            || (string.Equals(entry.PlatformId, context.Invocation.PlatformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.PlatformUserId, senderId, StringComparison.OrdinalIgnoreCase)));

        if (index < 0)
        {
            await SendReplyAsync(context, localizer, "queueNotWaiting", _fallbackNotWaiting, [queue.Title], cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendReplyAsync(
            context,
            localizer,
            "queuePosition",
            _fallbackPosition,
            [
                (index + 1).ToString(CultureInfo.InvariantCulture),
                waiting.Count.ToString(CultureInfo.InvariantCulture),
                queue.Title,
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks whether the invoking actor holds <see cref="QueuesPlugin.UiQueuesManagePermissionKey"/>.
    /// </summary>
    private async ValueTask<bool> CanManageQueuesAsync(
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
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, QueuesPlugin.UiQueuesManagePermissionKey, cancellationToken)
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
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, QueuesPlugin.UiQueuesManagePermissionKey, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Sends a summary status reply for <paramref name="queue"/>.
    /// </summary>
    private static ValueTask SendStatusReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        WorkspaceViewerQueue queue,
        CancellationToken cancellationToken)
    {
        int waitingCount = queue.Entries.Count(static e => e.Status == ViewerQueueEntryStatus.Waiting);
        return SendReplyAsync(
            context,
            localizer,
            "queueStatus",
            _fallbackStatus,
            [
                queue.Title,
                queue.Slug,
                queue.Status.ToString(),
                waitingCount.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken);
    }

    /// <summary>
    /// Resolves the normalized sender user identifier from <paramref name="context"/>.
    /// </summary>
    private static string ResolveSenderUserId(BuiltInCommandContext context) =>
        !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

    /// <summary>
    /// Maps machine-readable join failure reasons to human-readable chat explanations.
    /// </summary>
    private static string FormatJoinFailureReason(string? reason) => reason switch
    {
        "queue_not_open" => "the queue is not open",
        "already_in_queue" => "you are already in the queue",
        "queue_full" => "the queue is full",
        "insufficient_points" => "insufficient loyalty points",
        "insufficient_points_balance" => "minimum points balance not met",
        "platform_not_allowed" => "this platform is not allowed for this queue",
        "linked_platform_required" => "an eligible linked platform account is required",
        "follower_required" => "followers only",
        "vip_required" => "VIPs only",
        "subscription_tier_required" => "required subscription tier not met",
        "discord_role_required" => "required Discord role not held",
        "custom_group_required" => "required permission group membership not met",
        null => "not eligible",
        _ => reason,
    };

    /// <summary>
    /// Resolves a localized response template from the <c>queues</c> module and sends it via <paramref name="context"/>.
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
                    _queuesModuleName,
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
