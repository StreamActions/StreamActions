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
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Common;
using System.Globalization;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Provides Twitch Channel Points <see cref="IPlatformActionHandler"/> implementations.
/// </summary>
internal static class TwitchChannelPointsActions
{
    #region Private Constants

    /// <summary>
    /// Hierarchical category path for Channel Points Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _categoryPath = ["Twitch", "Api", "Channel Points"];

    #endregion Private Constants

    #region Internal Methods

    /// <summary>
    /// Creates all Twitch Channel Points Action Block handlers.
    /// </summary>
    /// <returns>The Channel Points action handlers.</returns>
    internal static IReadOnlyList<IPlatformActionHandler> CreateHandlers() =>
    [
        new CreateCustomRewardActionHandler(),
        new UpdateCustomRewardActionHandler(),
        new DeleteCustomRewardActionHandler(),
        new UpdateRedemptionStatusActionHandler(),
        new SetCustomRewardEnabledActionHandler(),
        new SetCustomRewardPausedActionHandler(),
    ];

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Resolves paired enable-flag and numeric-limit parameters for Channel Points rewards.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="enabledKey">The optional boolean enable flag key.</param>
    /// <param name="limitKey">The optional integer limit key.</param>
    /// <returns>A tuple of optional enable flag and limit value.</returns>
    private static (bool? Enabled, int? Limit) ParsePairedLimit(
        IReadOnlyDictionary<string, string> parameters,
        string enabledKey,
        string limitKey)
    {
        bool? isEnabled = TwitchActionHelpers.GetOptionalBool(parameters, enabledKey);
        int? limit = TwitchActionHelpers.GetOptionalInt(parameters, limitKey, min: 1);

        if (limit.HasValue && !isEnabled.HasValue)
        {
            isEnabled = true;
        }
        else if (isEnabled is true && !limit.HasValue)
        {
            throw new ArgumentException($"Parameter '{limitKey}' is required when '{enabledKey}' is true.", nameof(parameters));
        }
        else if (isEnabled is false && !limit.HasValue)
        {
            limit = 1;
        }

        return (isEnabled, limit);
    }

    #endregion Private Methods

    #region Nested Handlers

    /// <summary>
    /// Twitch action creating a custom Channel Points reward (<c>twitch.api.channel_points.create_reward</c>).
    /// </summary>
    private sealed class CreateCustomRewardActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channel_points.create_reward";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _categoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Create Custom Reward";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelPointsCreateReward;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "rewardId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("title", "Reward Title (max 45 chars)", ActionInputKind.TemplateString, IsRequired: true),
            new("cost", "Reward Cost", ActionInputKind.Integer, IsRequired: true),
            new("prompt", "Prompt (optional, max 200 chars)", ActionInputKind.TemplateString, IsRequired: false),
            new("isEnabled", "Enabled", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "true"),
            new("backgroundColor", "Background Color (#RRGGBB, optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("isUserInputRequired", "Require User Input", ActionInputKind.Boolean, IsRequired: false),
            new("maxPerStream", "Max Per Stream (optional)", ActionInputKind.Integer, IsRequired: false),
            new("maxPerUserPerStream", "Max Per User Per Stream (optional)", ActionInputKind.Integer, IsRequired: false),
            new("globalCooldownSeconds", "Global Cooldown Seconds (optional)", ActionInputKind.Integer, IsRequired: false),
            new("shouldRedemptionsSkipRequestQueue", "Skip Request Queue", ActionInputKind.Boolean, IsRequired: false),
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

                int cost = TwitchActionHelpers.GetRequiredInt(resolvedParameters, "cost", min: 1);
                string? prompt = TwitchActionHelpers.GetOptionalString(resolvedParameters, "prompt");
                if (prompt is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(prompt, 200, "prompt");
                }

                bool? isEnabled = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isEnabled");
                string? backgroundColor = TwitchActionHelpers.GetOptionalString(resolvedParameters, "backgroundColor");
                bool? isUserInputRequired = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isUserInputRequired");
                (bool? maxPerStreamEnabled, int? maxPerStream) = ParsePairedLimit(resolvedParameters, "isMaxPerStreamEnabled", "maxPerStream");
                (bool? maxPerUserEnabled, int? maxPerUser) = ParsePairedLimit(resolvedParameters, "isMaxPerUserPerStreamEnabled", "maxPerUserPerStream");
                (bool? cooldownEnabled, int? cooldownSeconds) = ParsePairedLimit(resolvedParameters, "isGlobalCooldownEnabled", "globalCooldownSeconds");
                bool? skipQueue = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "shouldRedemptionsSkipRequestQueue");

                ResponseData<ChannelPointsReward>? rawResponse = await ChannelPointsReward.CreateCustomReward(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    new ChannelPointsRewardCreationParameters
                    {
                        Title = title,
                        Cost = cost,
                        Prompt = prompt,
                        IsEnabled = isEnabled,
                        BackgroundColor = backgroundColor,
                        IsUserInputRequired = isUserInputRequired,
                        IsMaxPerStreamEnabled = maxPerStreamEnabled,
                        MaxPerStream = maxPerStream,
                        IsMaxPerUserPerStreamEnabled = maxPerUserEnabled,
                        MaxPerUserPerStream = maxPerUser,
                        IsGlobalCooldownEnabled = cooldownEnabled,
                        GlobalCooldownSeconds = cooldownSeconds,
                        ShouldRedemptionsSkipRequestQueue = skipQueue,
                    }).ConfigureAwait(false);

                ResponseData<ChannelPointsReward> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                ChannelPointsReward? created = response.Data is { Count: > 0 } data ? data[0] : null;
                return created?.Id?.ToString("D", CultureInfo.InvariantCulture);
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action updating a custom Channel Points reward (<c>twitch.api.channel_points.update_reward</c>).
    /// </summary>
    private sealed class UpdateCustomRewardActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channel_points.update_reward";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _categoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Custom Reward";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelPointsUpdateReward;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "rewardId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("rewardId", "Reward ID (GUID)", ActionInputKind.TemplateString, IsRequired: true),
            new("title", "Reward Title (optional, max 45 chars)", ActionInputKind.TemplateString, IsRequired: false),
            new("cost", "Reward Cost (optional)", ActionInputKind.Integer, IsRequired: false),
            new("prompt", "Prompt (optional, max 200 chars)", ActionInputKind.TemplateString, IsRequired: false),
            new("isEnabled", "Enabled (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("isPaused", "Paused (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("backgroundColor", "Background Color (#RRGGBB, optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("isUserInputRequired", "Require User Input (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("maxPerStream", "Max Per Stream (optional)", ActionInputKind.Integer, IsRequired: false),
            new("maxPerUserPerStream", "Max Per User Per Stream (optional)", ActionInputKind.Integer, IsRequired: false),
            new("globalCooldownSeconds", "Global Cooldown Seconds (optional)", ActionInputKind.Integer, IsRequired: false),
            new("shouldRedemptionsSkipRequestQueue", "Skip Request Queue (optional)", ActionInputKind.Boolean, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                Guid rewardId = TwitchActionHelpers.GetRequiredGuid(resolvedParameters, "rewardId");
                string? title = TwitchActionHelpers.GetOptionalString(resolvedParameters, "title");
                if (title is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(title, 45, "title");
                }

                int? cost = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "cost", min: 1);
                string? prompt = TwitchActionHelpers.GetOptionalString(resolvedParameters, "prompt");
                if (prompt is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(prompt, 200, "prompt");
                }

                bool? isEnabled = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isEnabled");
                bool? isPaused = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isPaused");
                string? backgroundColor = TwitchActionHelpers.GetOptionalString(resolvedParameters, "backgroundColor");
                bool? isUserInputRequired = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isUserInputRequired");
                (bool? maxPerStreamEnabled, int? maxPerStream) = ParsePairedLimit(resolvedParameters, "isMaxPerStreamEnabled", "maxPerStream");
                (bool? maxPerUserEnabled, int? maxPerUser) = ParsePairedLimit(resolvedParameters, "isMaxPerUserPerStreamEnabled", "maxPerUserPerStream");
                (bool? cooldownEnabled, int? cooldownSeconds) = ParsePairedLimit(resolvedParameters, "isGlobalCooldownEnabled", "globalCooldownSeconds");
                bool? skipQueue = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "shouldRedemptionsSkipRequestQueue");

                if (title is null
                    && !cost.HasValue
                    && prompt is null
                    && !isEnabled.HasValue
                    && !isPaused.HasValue
                    && backgroundColor is null
                    && !isUserInputRequired.HasValue
                    && !maxPerStreamEnabled.HasValue
                    && !maxPerUserEnabled.HasValue
                    && !cooldownEnabled.HasValue
                    && !skipQueue.HasValue)
                {
                    throw new ArgumentException("At least one reward field must be provided to update.", nameof(resolvedParameters));
                }

                ResponseData<ChannelPointsReward>? rawResponse = await ChannelPointsReward.UpdateCustomReward(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    rewardId,
                    new ChannelPointsRewardUpdateParameters
                    {
                        Title = title,
                        Cost = cost,
                        Prompt = prompt,
                        IsEnabled = isEnabled,
                        IsPaused = isPaused,
                        BackgroundColor = backgroundColor,
                        IsUserInputRequired = isUserInputRequired,
                        IsMaxPerStreamEnabled = maxPerStreamEnabled,
                        MaxPerStream = maxPerStream,
                        IsMaxPerUserPerStreamEnabled = maxPerUserEnabled,
                        MaxPerUserPerStream = maxPerUser,
                        IsGlobalCooldownEnabled = cooldownEnabled,
                        GlobalCooldownSeconds = cooldownSeconds,
                        ShouldRedemptionsSkipRequestQueue = skipQueue,
                    }).ConfigureAwait(false);

                ResponseData<ChannelPointsReward> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                ChannelPointsReward? updated = response.Data is { Count: > 0 } data ? data[0] : null;
                return updated?.Id?.ToString("D", CultureInfo.InvariantCulture) ?? rewardId.ToString("D", CultureInfo.InvariantCulture);
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action deleting a custom Channel Points reward (<c>twitch.api.channel_points.delete_reward</c>).
    /// </summary>
    private sealed class DeleteCustomRewardActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channel_points.delete_reward";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _categoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Delete Custom Reward";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelPointsDeleteReward;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("rewardId", "Reward ID (GUID)", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                Guid rewardId = TwitchActionHelpers.GetRequiredGuid(resolvedParameters, "rewardId");
                JsonApiResponse? rawResponse = await ChannelPointsReward
                    .DeleteCustomReward(lease.TwitchSession, lease.BroadcasterId, rewardId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return rewardId.ToString("D", CultureInfo.InvariantCulture);
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action fulfilling or canceling Channel Points reward redemptions (<c>twitch.api.channel_points.update_redemption</c>).
    /// </summary>
    private sealed class UpdateRedemptionStatusActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channel_points.update_redemption";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _categoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Redemption Status";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelPointsUpdateRedemption;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "redemptionStatus";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("rewardId", "Reward ID (GUID)", ActionInputKind.TemplateString, IsRequired: true),
            new("redemptionIds", "Redemption IDs (comma/semicolon GUIDs, max 50)", ActionInputKind.TemplateString, IsRequired: true),
            new("status", "Target Status", ActionInputKind.SelectList, IsRequired: true, DefaultValue: "Fulfilled", AllowedValues: ["Fulfilled", "Canceled"]),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                Guid rewardId = TwitchActionHelpers.GetRequiredGuid(resolvedParameters, "rewardId");
                string rawIds = TwitchActionHelpers.GetRequiredString(resolvedParameters, "redemptionIds", fallbackKey: "redemptionId");
                IReadOnlyList<string> rawGuidParts = TwitchActionHelpers.ParseList(rawIds);

                if (rawGuidParts.Count == 0)
                {
                    throw new ArgumentException("At least one redemption GUID must be provided.", nameof(resolvedParameters));
                }

                if (rawGuidParts.Count > 50)
                {
                    throw new ArgumentOutOfRangeException(nameof(resolvedParameters), rawGuidParts.Count, "At most 50 redemption GUIDs may be updated per request.");
                }

                List<Guid> redemptionGuids = new(rawGuidParts.Count);
                foreach (string part in rawGuidParts)
                {
                    if (!Guid.TryParse(part, out Guid parsedGuid) || parsedGuid == Guid.Empty)
                    {
                        throw new ArgumentException($"Invalid redemption GUID '{part}'.", nameof(resolvedParameters));
                    }

                    redemptionGuids.Add(parsedGuid);
                }

                string rawStatus = TwitchActionHelpers.GetRequiredString(resolvedParameters, "status");
                if (char.IsAsciiDigit(rawStatus[0])
                    || !Enum.TryParse(rawStatus, ignoreCase: true, out ChannelPointsRedemption.RedemptionStatus status)
                    || status is not ChannelPointsRedemption.RedemptionStatus.Fulfilled and not ChannelPointsRedemption.RedemptionStatus.Canceled)
                {
                    throw new ArgumentException("Parameter 'status' must be either 'Fulfilled' or 'Canceled'.", nameof(resolvedParameters));
                }

                ResponseData<ChannelPointsRedemption>? rawResponse = await ChannelPointsRedemption.UpdateRedemptionStatus(
                    lease.TwitchSession,
                    redemptionGuids,
                    lease.BroadcasterId,
                    rewardId,
                    new ChannelPointsRedemptionUpdateParameters
                    {
                        Status = status,
                    }).ConfigureAwait(false);

                ResponseData<ChannelPointsRedemption> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                ChannelPointsRedemption.RedemptionStatus resultStatus = response.Data is { Count: > 0 } data && data[0].Status.HasValue
                    ? data[0].Status!.Value
                    : status;
                return resultStatus.ToString().ToUpperInvariant();
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action enabling or disabling a custom Channel Points reward (<c>twitch.channel_points.set_enabled</c>).
    /// </summary>
    private sealed class SetCustomRewardEnabledActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.channel_points.set_enabled";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _categoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Set Custom Reward Enabled";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelPointsSetEnabled;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "rewardId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("rewardId", "Reward ID (GUID)", ActionInputKind.TemplateString, IsRequired: true),
            new("enabled", "Enabled", ActionInputKind.Boolean, IsRequired: true, DefaultValue: "true"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                Guid rewardId = TwitchActionHelpers.GetRequiredGuid(resolvedParameters, "rewardId");
                bool enabled = TwitchActionHelpers.GetRequiredBool(resolvedParameters, "enabled");

                ResponseData<ChannelPointsReward>? rawResponse = await ChannelPointsReward.UpdateCustomReward(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    rewardId,
                    new ChannelPointsRewardUpdateParameters
                    {
                        IsEnabled = enabled,
                    }).ConfigureAwait(false);

                ResponseData<ChannelPointsReward> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                ChannelPointsReward? updated = response.Data is { Count: > 0 } data ? data[0] : null;
                return updated?.Id?.ToString("D", CultureInfo.InvariantCulture) ?? rewardId.ToString("D", CultureInfo.InvariantCulture);
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action pausing or unpausing a custom Channel Points reward (<c>twitch.channel_points.set_paused</c>).
    /// </summary>
    private sealed class SetCustomRewardPausedActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.channel_points.set_paused";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _categoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Set Custom Reward Paused";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelPointsSetPaused;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "rewardId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("rewardId", "Reward ID (GUID)", ActionInputKind.TemplateString, IsRequired: true),
            new("paused", "Paused", ActionInputKind.Boolean, IsRequired: true, DefaultValue: "true"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                Guid rewardId = TwitchActionHelpers.GetRequiredGuid(resolvedParameters, "rewardId");
                bool paused = TwitchActionHelpers.GetRequiredBool(resolvedParameters, "paused");

                ResponseData<ChannelPointsReward>? rawResponse = await ChannelPointsReward.UpdateCustomReward(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    rewardId,
                    new ChannelPointsRewardUpdateParameters
                    {
                        IsPaused = paused,
                    }).ConfigureAwait(false);

                ResponseData<ChannelPointsReward> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                ChannelPointsReward? updated = response.Data is { Count: > 0 } data ? data[0] : null;
                return updated?.Id?.ToString("D", CultureInfo.InvariantCulture) ?? rewardId.ToString("D", CultureInfo.InvariantCulture);
            }, cancellationToken);
    }

    #endregion Nested Handlers
}
