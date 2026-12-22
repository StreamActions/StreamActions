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
using StreamActions.Common;
using StreamActions.Core.Commands;
using StreamActions.Core.Triggers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Implements the built-in <c>!bot alert</c> and <c>!alert</c> command (<c>bot.alert</c>) for panic queue controls and held alert moderation.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="AlertCommandHandler"/> class for dependency injection.
/// </para>
/// </remarks>
/// <param name="queueService">Optional announcement queue service.</param>
/// <param name="scheduler">Optional timed announcement queue scheduler.</param>
/// <param name="scopeFactory">Optional DI scope factory for resolving <see cref="IPermissionService"/>.</param>
/// <param name="localizer">Optional localizer for bot responses.</param>
/// <param name="timeProvider">Optional time provider.</param>
[Command(
    "alert",
    AllowCustomOverride = true,
    Description = "Controls overlay announcement queues, panic mute/pause, and held alert moderation.")]
[method: ActivatorUtilitiesConstructor]
public sealed class AlertCommandHandler(
    IAnnouncementQueueService? queueService = null,
    ITimedAnnouncementQueueScheduler? scheduler = null,
    IServiceScopeFactory? scopeFactory = null,
    IStreamActionsLocalizer? localizer = null,
    TimeProvider? timeProvider = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!alert</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["alert"];

    /// <summary>
    /// Localization module name for alert queue command replies.
    /// </summary>
    private const string _overlaysModuleName = "overlays";

    /// <summary>
    /// Canonical usage summary returned when arguments are invalid.
    /// </summary>
    private const string _usageSummary =
        "!bot alert <skip|pause|resume|clear|status|mute|approve|reject> ...";

    /// <summary>
    /// Optional announcement queue service.
    /// </summary>
    private readonly IAnnouncementQueueService? _queueService = queueService;

    /// <summary>
    /// Optional timed announcement queue scheduler.
    /// </summary>
    private readonly ITimedAnnouncementQueueScheduler? _scheduler = scheduler;

    /// <summary>
    /// Optional DI scope factory for resolving <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory = scopeFactory;

    /// <summary>
    /// Optional explicit permission service override used by unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot replies.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Optional time provider override.
    /// </summary>
    private readonly TimeProvider? _timeProvider = timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="AlertCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for unit testing.
    /// </summary>
    /// <param name="permissionService">The permission service instance, or <see langword="null"/>.</param>
    /// <param name="queueService">Optional announcement queue service.</param>
    /// <param name="scheduler">Optional timed announcement queue scheduler.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    internal AlertCommandHandler(
        IPermissionService? permissionService,
        IAnnouncementQueueService? queueService = null,
        ITimedAnnouncementQueueScheduler? scheduler = null,
        IStreamActionsLocalizer? localizer = null,
        TimeProvider? timeProvider = null)
        : this(queueService, scheduler, scopeFactory: null, localizer, timeProvider) =>
        this._permissionService = permissionService;

    /// <inheritdoc />
    public string CommandId => "bot.alert";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "alert";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => null;

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Sub-command verbs are normalized to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        IAnnouncementQueueService? queueService = this._queueService
            ?? (context.Services?.GetService(typeof(IAnnouncementQueueService)) as IAnnouncementQueueService);

        if (queueService is null)
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "alertQueueUnavailable",
                "{sender}, the overlay alert queue service is unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string action = context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0])
            ? "status"
            : context.Arguments[0].Trim().ToLowerInvariant();

        switch (action)
        {
            case "skip":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysPanic, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await HandleSkipAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "pause":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysPanic, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await this.HandlePauseAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "resume":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysPanic, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await this.HandleResumeAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "clear":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysQueueManage, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await HandleClearAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "status":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysView, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await HandleStatusAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "mute":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysPanic, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await HandleMuteAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "approve":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysQueueModerate, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await HandleApproveAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "reject":
                if (!await this.CheckPermissionAsync(context, BuiltInPermissionKeys.UiOverlaysQueueModerate, cancellationToken).ConfigureAwait(false))
                {
                    RejectPermission(context);
                    return;
                }

                await HandleRejectAsync(context, queueService, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            default:
                await SendReplyAsync(
                    context,
                    effectiveLocalizer,
                    "alertUsage",
                    "{sender}, usage: {1}",
                    [_usageSummary],
                    cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Handles <c>!bot alert skip [channel]</c>.
    /// </summary>
    private static async ValueTask HandleSkipAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        bool skipped = await queueService
            .SkipCurrentAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (skipped)
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertSkipped",
                "{sender}, skipped the active overlay alert.",
                [],
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertNoneActive",
                "{sender}, no overlay alert is currently playing.",
                [],
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles <c>!bot alert pause [channel] [duration]</c>.
    /// </summary>
    private async ValueTask HandlePauseAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        string? channel = null;
        TimeSpan? duration = null;

        if (context.Arguments.Count == 2 && !string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            string arg1 = context.Arguments[1].Trim();
            if (TryParseDuration(arg1, out TimeSpan parsed))
            {
                duration = parsed;
            }
            else
            {
                channel = arg1;
            }
        }
        else if (context.Arguments.Count >= 3)
        {
            channel = string.IsNullOrWhiteSpace(context.Arguments[1]) ? null : context.Arguments[1].Trim();
            string rawDuration = context.Arguments[2].Trim();
            if (!TryParseDuration(rawDuration, out TimeSpan parsed))
            {
                await SendReplyAsync(
                    context,
                    localizer,
                    "alertInvalidDuration",
                    "{sender}, invalid duration '{1}'. Example: 5m or 1m30s.",
                    [rawDuration],
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            duration = parsed;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;
        TimeProvider effectiveTime = this._timeProvider ?? context.TimeProvider;

        if (duration is TimeSpan delay)
        {
            DateTimeOffset resumeAtUtc = effectiveTime.GetUtcNow() + delay;
            await queueService
                .SetManualPauseUntilAsync(workspaceId, resumeAtUtc, channel, cancellationToken)
                .ConfigureAwait(false);

            ITimedAnnouncementQueueScheduler? scheduler = this._scheduler
                ?? (context.Services?.GetService(typeof(ITimedAnnouncementQueueScheduler)) as ITimedAnnouncementQueueScheduler);
            if (scheduler is not null)
            {
                await scheduler
                    .PauseQueueAsync(workspaceId, QueuePauseReason.Manual, scope, channel, delay, cancellationToken)
                    .ConfigureAwait(false);
            }

            string scopeLabel = channel ?? "all channels";
            await SendReplyAsync(
                context,
                localizer,
                "alertPausedTimed",
                "{sender}, paused alert queue ({1}) for {2}.",
                [scopeLabel, delay.ToString()],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await queueService
            .SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, scope, channel, cancellationToken)
            .ConfigureAwait(false);

        string targetLabel = channel ?? "all channels";
        await SendReplyAsync(
            context,
            localizer,
            "alertPaused",
            "{sender}, paused alert queue ({1}).",
            [targetLabel],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot alert resume [channel]</c>.
    /// </summary>
    private async ValueTask HandleResumeAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        string? channel = context.Arguments.Count >= 2 && !string.IsNullOrWhiteSpace(context.Arguments[1])
            ? context.Arguments[1].Trim()
            : null;
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;
        Guid workspaceId = context.Invocation.WorkspaceId;

        ITimedAnnouncementQueueScheduler? scheduler = this._scheduler
            ?? (context.Services?.GetService(typeof(ITimedAnnouncementQueueScheduler)) as ITimedAnnouncementQueueScheduler);
        if (scheduler is not null)
        {
            await scheduler
                .ResumeQueueAsync(workspaceId, QueuePauseReason.Manual, scope, channel, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await queueService
                .ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, scope, channel, cancellationToken)
                .ConfigureAwait(false);
        }

        string targetLabel = channel ?? "all channels";
        await SendReplyAsync(
            context,
            localizer,
            "alertResumed",
            "{sender}, resumed manual hold on alert queue ({1}).",
            [targetLabel],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot alert clear [channel]</c>.
    /// </summary>
    private static async ValueTask HandleClearAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        int cleared = await queueService
            .ClearQueuedAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        await SendReplyAsync(
            context,
            localizer,
            "alertCleared",
            "{sender}, cleared {1} queued overlay alert(s).",
            [cleared.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot alert status [channel]</c>.
    /// </summary>
    private static async ValueTask HandleStatusAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        string? channel = context.Arguments.Count >= 2 && !string.IsNullOrWhiteSpace(context.Arguments[1])
            ? context.Arguments[1].Trim()
            : null;
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;
        Guid workspaceId = context.Invocation.WorkspaceId;

        QueuePauseReason holds = await queueService
            .GetActiveHoldReasonsAsync(workspaceId, scope, channel, cancellationToken)
            .ConfigureAwait(false);
        bool isMuted = await queueService
            .IsTtsMutedAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<AnnouncementQueueItem> items = await queueService
            .GetItemsAsync(workspaceId, status: null, cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<AnnouncementQueueItem> scopedItems = channel is null
            ? items
            : items.Where(x => string.Equals(x.ChannelName, channel, StringComparison.OrdinalIgnoreCase));

        int queuedCount = 0;
        int reviewCount = 0;
        int heldCount = 0;
        int playingCount = 0;

        foreach (AnnouncementQueueItem item in scopedItems)
        {
            switch (item.Status)
            {
                case AnnouncementItemStatus.Queued:
                    queuedCount++;
                    break;
                case AnnouncementItemStatus.PendingReview:
                    reviewCount++;
                    break;
                case AnnouncementItemStatus.HeldForModeration:
                    heldCount++;
                    break;
                case AnnouncementItemStatus.Playing:
                    playingCount++;
                    break;
                case AnnouncementItemStatus.Completed:
                    break;
                case AnnouncementItemStatus.Expired:
                    break;
                case AnnouncementItemStatus.Rejected:
                    break;
                case AnnouncementItemStatus.Dropped:
                    break;
                default:
                    break;
            }
        }

        string holdSummary = holds == QueuePauseReason.None ? "Active" : $"Paused ({holds})";
        string muteSummary = isMuted ? "Muted" : "Unmuted";

        await SendReplyAsync(
            context,
            localizer,
            "alertStatus",
            "{sender}, Alert Queue [{1}] TTS={2} | Playing={3}, Queued={4}, PendingReview={5}, HeldForModeration={6}.",
            [
                holdSummary,
                muteSummary,
                playingCount.ToString(CultureInfo.InvariantCulture),
                queuedCount.ToString(CultureInfo.InvariantCulture),
                reviewCount.ToString(CultureInfo.InvariantCulture),
                heldCount.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot alert mute [on|off]</c>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Boolean toggle tokens are normalized to lowercase invariant.")]
    private static async ValueTask HandleMuteAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = context.Invocation.WorkspaceId;
        bool nextMuted;

        if (context.Arguments.Count >= 2 && !string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            string arg = context.Arguments[1].Trim().ToLowerInvariant();
            switch (arg)
            {
                case "on":
                case "true":
                case "mute":
                    nextMuted = true;
                    break;
                case "off":
                case "false":
                case "unmute":
                    nextMuted = false;
                    break;
                default:
                    await SendReplyAsync(
                        context,
                        localizer,
                        "alertMuteUsage",
                        "{sender}, usage: !bot alert mute [on|off]",
                        [],
                        cancellationToken).ConfigureAwait(false);
                    return;
            }
        }
        else
        {
            nextMuted = !await queueService.IsTtsMutedAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        await queueService.SetTtsMutedAsync(workspaceId, nextMuted, cancellationToken).ConfigureAwait(false);

        await SendReplyAsync(
            context,
            localizer,
            nextMuted ? "alertTtsMuted" : "alertTtsUnmuted",
            nextMuted ? "{sender}, overlay TTS is now muted." : "{sender}, overlay TTS is now unmuted.",
            [],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot alert approve &lt;id&gt; [redact]</c>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Flag tokens are normalized to lowercase invariant.")]
    private static async ValueTask HandleApproveAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 2 || string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertApproveUsage",
                "{sender}, usage: !bot alert approve <id> [redact]",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string idToken = context.Arguments[1].Trim();
        bool stripViewerMessage = context.Arguments.Count >= 3
            && context.Arguments[2].Trim().ToLowerInvariant() is "redact" or "strip" or "clean";

        (AnnouncementQueueItem? matched, string? errorMessage) = await ResolveItemByIdOrPrefixAsync(
            queueService,
            context.Invocation.WorkspaceId,
            idToken,
            static s => s is AnnouncementItemStatus.PendingReview or AnnouncementItemStatus.HeldForModeration,
            cancellationToken).ConfigureAwait(false);

        if (matched is null)
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertItemNotFound",
                "{sender}, {1}",
                [errorMessage ?? $"no approvable alert matching '{idToken}' was found."],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        bool approved = await queueService
            .ApproveItemWithAuditAsync(
                context.Invocation.WorkspaceId,
                matched.ItemId,
                stripViewerMessage: stripViewerMessage,
                redactedMessageOverride: null,
                moderatedByPanelUserId: context.ActorIdentity.PanelUserId,
                moderatorDisplayName: context.Invocation.Sender.DisplayName,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (approved)
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertApproved",
                stripViewerMessage
                    ? "{sender}, approved alert {1} with viewer message redacted."
                    : "{sender}, approved alert {1}.",
                [matched.ItemId.ToString("D")[..8]],
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertApproveFailed",
                "{sender}, alert {1} is no longer in an approvable state.",
                [matched.ItemId.ToString("D")[..8]],
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles <c>!bot alert reject &lt;id&gt;</c>.
    /// </summary>
    private static async ValueTask HandleRejectAsync(
        BuiltInCommandContext context,
        IAnnouncementQueueService queueService,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 2 || string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertRejectUsage",
                "{sender}, usage: !bot alert reject <id>",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string idToken = context.Arguments[1].Trim();
        (AnnouncementQueueItem? matched, string? errorMessage) = await ResolveItemByIdOrPrefixAsync(
            queueService,
            context.Invocation.WorkspaceId,
            idToken,
            static s => s is AnnouncementItemStatus.PendingReview
                or AnnouncementItemStatus.HeldForModeration
                or AnnouncementItemStatus.Queued,
            cancellationToken).ConfigureAwait(false);

        if (matched is null)
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertItemNotFound",
                "{sender}, {1}",
                [errorMessage ?? $"no rejectable alert matching '{idToken}' was found."],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        bool rejected = await queueService
            .RejectItemWithAuditAsync(
                context.Invocation.WorkspaceId,
                matched.ItemId,
                moderatedByPanelUserId: context.ActorIdentity.PanelUserId,
                moderatorDisplayName: context.Invocation.Sender.DisplayName,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (rejected)
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertRejected",
                "{sender}, rejected alert {1}.",
                [matched.ItemId.ToString("D")[..8]],
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendReplyAsync(
                context,
                localizer,
                "alertRejectFailed",
                "{sender}, alert {1} could not be rejected.",
                [matched.ItemId.ToString("D")[..8]],
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves an announcement item by full <see cref="Guid"/> or unique hexadecimal prefix.
    /// </summary>
    private static async ValueTask<(AnnouncementQueueItem? Item, string? ErrorMessage)> ResolveItemByIdOrPrefixAsync(
        IAnnouncementQueueService queueService,
        Guid workspaceId,
        string idOrPrefix,
        Func<AnnouncementItemStatus, bool> statusFilter,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<AnnouncementQueueItem> items = await queueService
            .GetItemsAsync(workspaceId, status: null, cancellationToken)
            .ConfigureAwait(false);

        List<AnnouncementQueueItem> candidates = [.. items.Where(x => statusFilter(x.Status))];

        if (Guid.TryParse(idOrPrefix, out Guid exactId))
        {
            AnnouncementQueueItem? exact = candidates.FirstOrDefault(x => x.ItemId == exactId);
            return exact is not null
                ? (exact, null)
                : (null, $"no matching alert found with ID '{idOrPrefix}'.");
        }

        string normalizedPrefix = idOrPrefix.Replace("-", string.Empty, StringComparison.Ordinal);
        List<AnnouncementQueueItem> matches =
        [
            .. candidates.Where(x =>
                x.ItemId.ToString("N").StartsWith(normalizedPrefix, StringComparison.OrdinalIgnoreCase)),
        ];

        return matches.Count switch
        {
            0 => (null, $"no matching alert found for prefix '{idOrPrefix}'."),
            1 => (matches[0], null),
            _ => (null, $"prefix '{idOrPrefix}' matched {matches.Count} alerts; please provide a longer prefix."),
        };
    }

    /// <summary>
    /// Evaluates whether the invoking actor holds <paramref name="permissionKey"/>.
    /// </summary>
    private async ValueTask<bool> CheckPermissionAsync(
        BuiltInCommandContext context,
        string permissionKey,
        CancellationToken cancellationToken)
    {
        IPermissionService? direct = this._permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);
        if (direct is not null)
        {
            return await direct
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, permissionKey, cancellationToken)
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
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, permissionKey, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.IsRoot
            || context.ActorIdentity.IsGlobalAdmin
            || context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Broadcaster)
            || context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Records a <see cref="CommandDispatchStatus.PermissionDenied"/> result on <paramref name="context"/>.
    /// </summary>
    private static void RejectPermission(BuiltInCommandContext context) =>
        context.Result = CommandDispatchResult.Rejected(
            CommandDispatchStatus.PermissionDenied,
            context.MatchedTrigger,
            "You do not have permission to execute this alert queue command.");

    /// <summary>
    /// Attempts to parse a positive duration token via <see cref="Util.DurationStringToTimeSpan"/>.
    /// </summary>
    private static bool TryParseDuration(string token, out TimeSpan duration)
    {
        try
        {
            TimeSpan parsed = Util.DurationStringToTimeSpan(token);
            if (parsed > TimeSpan.Zero)
            {
                duration = parsed;
                return true;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // Token is not a valid duration expression.
        }

        duration = default;
        return false;
    }

    /// <summary>
    /// Resolves a localized response template and sends it via <see cref="BuiltInCommandContext.SendReplyAsync"/>.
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
                    _overlaysModuleName,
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
