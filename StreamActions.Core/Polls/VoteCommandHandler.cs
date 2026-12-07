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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Polls;

/// <summary>
/// Implements the built-in <c>!vote &lt;selection&gt;</c> and <c>!vote &lt;slug-or-custom-cmd&gt; &lt;selection&gt;</c>
/// command (<c>bot.vote</c>) allowing viewers to vote on the active primary poll or target a specific non-primary poll.
/// </summary>
[Command(
    "vote",
    Aliases = ["v"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Cast a vote in the active primary poll or a specified workspace poll.")]
public sealed class VoteCommandHandler(
    IPollService? pollService = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Localization module name for poll responses.
    /// </summary>
    private const string _pollsModuleName = "polls";

    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!vote</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["vote"];

    /// <summary>
    /// Fallback English message when the poll service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, polls are currently unavailable.";

    /// <summary>
    /// Fallback English message when no active primary poll exists.
    /// </summary>
    private const string _fallbackNoPrimary = "{sender}, there is no active primary poll right now.";

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !vote <option> or !vote <slug-or-command> <option>";

    /// <summary>
    /// Fallback English confirmation when a vote is recorded.
    /// </summary>
    private const string _fallbackVoteRecorded = "{sender}, your vote on '{1}' was recorded: {2}.";

    /// <summary>
    /// Fallback English confirmation when an existing vote is changed.
    /// </summary>
    private const string _fallbackVoteChanged = "{sender}, your vote on '{1}' was updated to: {2}.";

    /// <summary>
    /// Fallback English failure notice when a vote cannot be cast.
    /// </summary>
    private const string _fallbackVoteFailed = "{sender}, could not vote on '{1}': {2}.";

    /// <summary>
    /// Optional poll service.
    /// </summary>
    private readonly IPollService? _pollService = pollService;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.vote";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "vote";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Command triggers and slugs are matched in lowercase invariant.")]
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
        string trimmedRaw = !string.IsNullOrWhiteSpace(context.RawArguments)
            ? context.RawArguments.Trim()
            : string.Join(' ', args).Trim();

        if (args.Count == 0 || string.IsNullOrWhiteSpace(trimmedRaw))
        {
            await SendReplyAsync(context, effectiveLocalizer, "voteUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        WorkspacePoll? targetPoll = null;
        string selectionInput = trimmedRaw;

        if (args.Count >= 2 && !string.IsNullOrWhiteSpace(args[0]))
        {
            string candidate = args[0].Trim().TrimStart('!').ToLowerInvariant();
            IReadOnlyList<WorkspacePoll> activePolls = await service
                .ListByWorkspaceAsync(workspaceId, includeClosed: false, includeDetails: true, cancellationToken)
                .ConfigureAwait(false);

            WorkspacePoll? matchedNonPrimaryOrNamed = activePolls
                .OrderByDescending(static p => p.Status == EngagementInstanceStatus.Open)
                .FirstOrDefault(p =>
                    string.Equals(p.Slug, candidate, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(p.CustomVotingCommand)
                            && string.Equals(p.CustomVotingCommand, candidate, StringComparison.OrdinalIgnoreCase)));

            if (matchedNonPrimaryOrNamed is not null)
            {
                targetPoll = matchedNonPrimaryOrNamed;
                selectionInput = ExtractRemainderAfterFirstToken(trimmedRaw);
            }
        }

        if (targetPoll is null)
        {
            targetPoll = await service.GetPrimaryActiveAsync(workspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (targetPoll is null)
            {
                await SendReplyAsync(context, effectiveLocalizer, "pollNoPrimary", _fallbackNoPrimary, [], cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(selectionInput))
        {
            await SendReplyAsync(context, effectiveLocalizer, "voteUsage", _fallbackUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string senderId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId.Trim()
            : context.Invocation.Sender.Username.Trim();

        PollVoteResult result = await service.CastVoteFromInputAsync(
            new PollVoteFromInputRequest(
                WorkspaceId: workspaceId,
                PollId: targetPoll.Id,
                Input: selectionInput,
                PlatformId: context.Invocation.PlatformId,
                PlatformUserId: senderId,
                DisplayName: context.Invocation.Sender.DisplayName,
                IsBareChatMessage: false,
                IsNonChatChannel: false,
                Designations: context.ActorIdentity.Designations),
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded || result.SelectedOptions is not { Count: > 0 })
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "voteFailed",
                _fallbackVoteFailed,
                [targetPoll.Title, FormatVoteFailureReason(result.FailureReason)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string chosenLabels = string.Join(", ", result.SelectedOptions.Select(static o => $"#{o.OptionNumber} {o.Label}"));
        if (result.ReplacedPreviousVote)
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "voteChanged",
                _fallbackVoteChanged,
                [targetPoll.Title, chosenLabels],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendReplyAsync(
            context,
            effectiveLocalizer,
            "voteRecorded",
            _fallbackVoteRecorded,
            [targetPoll.Title, chosenLabels],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Maps machine-readable vote failure codes to human-readable chat explanations.
    /// </summary>
    /// <param name="reason">The normalized failure reason.</param>
    /// <returns>A human-readable failure message.</returns>
    internal static string FormatVoteFailureReason(string? reason) => reason switch
    {
        "poll_not_open" => "the poll is not open",
        "already_voted" => "you have already voted",
        "invalid_vote_option" => "invalid option",
        "no_options_selected" => "no options selected",
        "too_many_choices" => "too many options selected",
        "platform_not_allowed" => "this platform is not allowed for this poll",
        "linked_platform_required" => "an eligible linked platform account is required",
        "follower_required" => "followers only",
        "vip_required" => "VIPs only",
        "subscription_tier_required" => "required subscription tier not met",
        "discord_role_required" => "required Discord role not held",
        "custom_group_required" => "required permission group membership not met",
        "insufficient_points_balance" => "minimum points balance not met",
        null => "vote rejected",
        _ => reason,
    };

    /// <summary>
    /// Extracts the trimmed substring following the first whitespace-delimited token in <paramref name="trimmedRaw"/>.
    /// </summary>
    private static string ExtractRemainderAfterFirstToken(string trimmedRaw)
    {
        for (int i = 0; i < trimmedRaw.Length; i++)
        {
            if (char.IsWhiteSpace(trimmedRaw[i]))
            {
                return trimmedRaw[(i + 1)..].Trim();
            }
        }

        return string.Empty;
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
