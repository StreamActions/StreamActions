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

using StreamActions.Abstractions.Actions;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Ads;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Polls;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.Api.Raids.Objects;
using System.Globalization;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Provides Twitch Polls, Predictions, Ads, and Raids <see cref="IPlatformActionHandler"/> implementations.
/// </summary>
internal static class TwitchPollsPredictionsAdsRaidsActions
{
    #region Private Constants

    /// <summary>
    /// Hierarchical category path for Polls Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _pollsCategoryPath = ["Twitch", "Api", "Polls"];

    /// <summary>
    /// Hierarchical category path for Predictions Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _predictionsCategoryPath = ["Twitch", "Api", "Predictions"];

    /// <summary>
    /// Hierarchical category path for Ads Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _adsCategoryPath = ["Twitch", "Api", "Ads"];

    /// <summary>
    /// Hierarchical category path for Raids Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _raidsCategoryPath = ["Twitch", "Api", "Raids"];

    #endregion Private Constants

    #region Internal Methods

    /// <summary>
    /// Creates all Polls, Predictions, Ads, and Raids Action Block handlers.
    /// </summary>
    /// <returns>The Polls, Predictions, Ads, and Raids action handlers.</returns>
    internal static IReadOnlyList<IPlatformActionHandler> CreateHandlers() =>
    [
        new CreatePollActionHandler(),
        new EndPollActionHandler(),
        new CreatePredictionActionHandler(),
        new EndPredictionActionHandler(),
        new StartCommercialActionHandler(),
        new SnoozeNextAdActionHandler(),
        new StartRaidActionHandler(),
        new CancelRaidActionHandler(),
    ];

    #endregion Internal Methods

    #region Nested Polls Handlers

    /// <summary>
    /// Twitch action creating a channel poll (<c>twitch.api.polls.create</c>).
    /// </summary>
    private sealed class CreatePollActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.polls.create";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _pollsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Create Poll";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.PollsCreate;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "pollId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("title", "Poll Title (max 60 chars)", ActionInputKind.TemplateString, IsRequired: true),
            new("choices", "Choices (2-5 items separated by comma, semicolon, or newline)", ActionInputKind.TemplateString, IsRequired: true),
            new("duration", "Duration Seconds (15-1800)", ActionInputKind.Integer, IsRequired: true),
            new("channelPointsVotingEnabled", "Allow Channel Points Extra Votes", ActionInputKind.Boolean, IsRequired: false),
            new("channelPointsPerVote", "Channel Points Per Extra Vote (1-1000000)", ActionInputKind.Integer, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string title = TwitchActionHelpers.GetRequiredString(resolvedParameters, "title");
                TwitchActionHelpers.ValidateMaxLength(title, 60, "title");

                string rawChoices = TwitchActionHelpers.GetRequiredString(resolvedParameters, "choices");
                IReadOnlyList<string> choiceTitles = TwitchActionHelpers.ParseList(rawChoices, allowNewlines: true);
                if (choiceTitles.Count is < 2 or > 5)
                {
                    throw new ArgumentOutOfRangeException(nameof(resolvedParameters), choiceTitles.Count, "A poll must have between 2 and 5 choices.");
                }

                List<PollCreationChoice> choices = new(choiceTitles.Count);
                foreach (string choiceTitle in choiceTitles)
                {
                    TwitchActionHelpers.ValidateMaxLength(choiceTitle, 25, "choices");
                    choices.Add(new PollCreationChoice { Title = choiceTitle });
                }

                int duration = TwitchActionHelpers.GetRequiredInt(resolvedParameters, "duration", min: 15, max: 1800);
                bool? cpVotingEnabled = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "channelPointsVotingEnabled");
                int? cpPerVote = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "channelPointsPerVote", min: 1, max: 1000000);

                if (cpVotingEnabled is true && !cpPerVote.HasValue)
                {
                    throw new ArgumentException("Parameter 'channelPointsPerVote' is required when 'channelPointsVotingEnabled' is true.", nameof(resolvedParameters));
                }

                ResponseData<Poll>? rawResponse = await Poll.CreatePoll(
                    lease.TwitchSession,
                    new PollCreationParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Title = title,
                        Choices = choices,
                        Duration = duration,
                        ChannelPointsVotingEnabled = cpVotingEnabled,
                        ChannelPointsPerVote = cpPerVote,
                    }).ConfigureAwait(false);

                ResponseData<Poll> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action ending or archiving an active poll (<c>twitch.api.polls.end</c>).
    /// </summary>
    private sealed class EndPollActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.polls.end";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _pollsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "End Poll";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.PollsEnd;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "pollId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("pollId", "Poll ID", ActionInputKind.TemplateString, IsRequired: true),
            new("status", "End Status", ActionInputKind.SelectList, IsRequired: true, DefaultValue: "TERMINATED", AllowedValues: ["TERMINATED", "ARCHIVED"]),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string pollId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "pollId");
                string rawStatus = TwitchActionHelpers.GetRequiredString(resolvedParameters, "status");

                if (char.IsAsciiDigit(rawStatus[0])
                    || !Enum.TryParse(rawStatus, ignoreCase: true, out Poll.PollStatus status)
                    || status is not Poll.PollStatus.Terminated and not Poll.PollStatus.Archived)
                {
                    throw new ArgumentException("Parameter 'status' must be either 'TERMINATED' or 'ARCHIVED'.", nameof(resolvedParameters));
                }

                ResponseData<Poll>? rawResponse = await Poll.EndPoll(
                    lease.TwitchSession,
                    new PollEndParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Id = pollId,
                        Status = status,
                    }).ConfigureAwait(false);

                ResponseData<Poll> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id ?? pollId : pollId;
            }, cancellationToken);
    }

    #endregion Nested Polls Handlers

    #region Nested Predictions Handlers

    /// <summary>
    /// Twitch action creating a channel points prediction (<c>twitch.api.predictions.create</c>).
    /// </summary>
    private sealed class CreatePredictionActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.predictions.create";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _predictionsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Create Prediction";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.PredictionsCreate;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "predictionId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("title", "Prediction Title (max 45 chars)", ActionInputKind.TemplateString, IsRequired: true),
            new("outcomes", "Outcomes (2-10 items separated by comma, semicolon, or newline)", ActionInputKind.TemplateString, IsRequired: true),
            new("predictionWindowSeconds", "Prediction Window Seconds (30-1800)", ActionInputKind.Integer, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string title = TwitchActionHelpers.GetRequiredString(resolvedParameters, "title");
                TwitchActionHelpers.ValidateMaxLength(title, 45, "title");

                string rawOutcomes = TwitchActionHelpers.GetRequiredString(resolvedParameters, "outcomes");
                IReadOnlyList<string> outcomeTitles = TwitchActionHelpers.ParseList(rawOutcomes, allowNewlines: true);
                if (outcomeTitles.Count is < 2 or > 10)
                {
                    throw new ArgumentOutOfRangeException(nameof(resolvedParameters), outcomeTitles.Count, "A prediction must have between 2 and 10 outcomes.");
                }

                List<PredictionCreationOutcome> outcomes = new(outcomeTitles.Count);
                foreach (string outcomeTitle in outcomeTitles)
                {
                    TwitchActionHelpers.ValidateMaxLength(outcomeTitle, 25, "outcomes");
                    outcomes.Add(new PredictionCreationOutcome { Title = outcomeTitle });
                }

                int windowSeconds = TwitchActionHelpers.GetRequiredInt(resolvedParameters, "predictionWindowSeconds", min: 30, max: 1800);

                ResponseData<Prediction>? rawResponse = await Prediction.CreatePrediction(
                    lease.TwitchSession,
                    new PredictionCreationParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Title = title,
                        Outcomes = outcomes,
                        PredictionWindowSeconds = windowSeconds,
                    }).ConfigureAwait(false);

                ResponseData<Prediction> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id?.ToString("D", CultureInfo.InvariantCulture) : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action resolving, canceling, or locking an active prediction (<c>twitch.api.predictions.end</c>).
    /// </summary>
    private sealed class EndPredictionActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.predictions.end";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _predictionsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "End Prediction";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.PredictionsEnd;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "predictionId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("predictionId", "Prediction ID (GUID)", ActionInputKind.TemplateString, IsRequired: true),
            new("status", "Target Status", ActionInputKind.SelectList, IsRequired: true, DefaultValue: "RESOLVED", AllowedValues: ["RESOLVED", "CANCELED", "LOCKED"]),
            new("winningOutcomeId", "Winning Outcome ID (GUID, required when RESOLVED)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                Guid predictionId = TwitchActionHelpers.GetRequiredGuid(resolvedParameters, "predictionId");
                string rawStatus = TwitchActionHelpers.GetRequiredString(resolvedParameters, "status");

                if (char.IsAsciiDigit(rawStatus[0])
                    || !Enum.TryParse(rawStatus, ignoreCase: true, out Prediction.PredictionStatus status)
                    || status is not Prediction.PredictionStatus.Resolved
                        and not Prediction.PredictionStatus.Canceled
                        and not Prediction.PredictionStatus.Locked)
                {
                    throw new ArgumentException("Parameter 'status' must be 'RESOLVED', 'CANCELED', or 'LOCKED'.", nameof(resolvedParameters));
                }

                Guid? winningOutcomeId = TwitchActionHelpers.GetOptionalGuid(resolvedParameters, "winningOutcomeId");
                if (status == Prediction.PredictionStatus.Resolved && !winningOutcomeId.HasValue)
                {
                    throw new ArgumentException("Parameter 'winningOutcomeId' is required when ending a prediction with status 'RESOLVED'.", nameof(resolvedParameters));
                }

                ResponseData<Prediction>? rawResponse = await Prediction.EndPrediction(
                    lease.TwitchSession,
                    new PredictionEndParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Id = predictionId,
                        Status = status,
                        WinningOutcomeId = winningOutcomeId,
                    }).ConfigureAwait(false);

                ResponseData<Prediction> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data
                    ? data[0].Id?.ToString("D", CultureInfo.InvariantCulture) ?? predictionId.ToString("D", CultureInfo.InvariantCulture)
                    : predictionId.ToString("D", CultureInfo.InvariantCulture);
            }, cancellationToken);
    }

    #endregion Nested Predictions Handlers

    #region Nested Ads Handlers

    /// <summary>
    /// Twitch action starting a commercial break (<c>twitch.api.ads.start_commercial</c>).
    /// </summary>
    private sealed class StartCommercialActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.ads.start_commercial";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _adsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Start Commercial";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.AdsStartCommercial;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "retryAfterSeconds";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("length", "Commercial Length Seconds (1-180)", ActionInputKind.Integer, IsRequired: true, DefaultValue: "30"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                int length = TwitchActionHelpers.GetRequiredInt(resolvedParameters, "length", min: 1, max: 180);

                ResponseData<Commercial>? rawResponse = await Commercial.StartCommercial(
                    lease.TwitchSession,
                    new StartCommercialParameters
                    {
                        BroadcasterId = lease.BroadcasterId,
                        Length = length,
                    }).ConfigureAwait(false);

                ResponseData<Commercial> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data && data[0].RetryAfterSeconds.HasValue
                    ? data[0].RetryAfterSeconds!.Value.ToString(CultureInfo.InvariantCulture)
                    : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action snoozing the next scheduled automatic mid-roll ad (<c>twitch.api.ads.snooze_next</c>).
    /// </summary>
    private sealed class SnoozeNextAdActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.ads.snooze_next";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _adsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Snooze Next Ad";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.AdsSnoozeNext;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "nextAdAt";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters => [];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                ResponseData<AdSchedule>? rawResponse = await AdSchedule
                    .SnoozeNextAd(lease.TwitchSession, lease.BroadcasterId)
                    .ConfigureAwait(false);

                ResponseData<AdSchedule> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data && data[0].NextAdAt.HasValue
                    ? data[0].NextAdAt!.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                    : null;
            }, cancellationToken);
    }

    #endregion Nested Ads Handlers

    #region Nested Raids Handlers

    /// <summary>
    /// Twitch action starting a raid to another broadcaster (<c>twitch.api.raids.start</c>).
    /// </summary>
    private sealed class StartRaidActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.raids.start";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _raidsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Start Raid";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.RaidsStart;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("toBroadcaster", "Target Broadcaster ID or Login", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string rawTarget = TwitchActionHelpers.GetRequiredString(resolvedParameters, "toBroadcaster");
                string toBroadcasterId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawTarget, "toBroadcaster", cancellationToken)
                    .ConfigureAwait(false);

                ResponseData<Raid>? rawResponse = await Raid
                    .StartARaid(lease.TwitchSession, lease.BroadcasterId, toBroadcasterId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return toBroadcasterId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action canceling a pending raid (<c>twitch.api.raids.cancel</c>).
    /// </summary>
    private sealed class CancelRaidActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.raids.cancel";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _raidsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Cancel Raid";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.RaidsCancel;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters => [];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                JsonApiResponse? rawResponse = await Raid
                    .CancelARaid(lease.TwitchSession, lease.BroadcasterId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return "canceled";
            }, cancellationToken);
    }

    #endregion Nested Raids Handlers
}
