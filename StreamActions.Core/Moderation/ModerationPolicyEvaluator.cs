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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Evaluates static and escalating <see cref="ModerationPunishmentPolicy"/> ladders with strike decay and warning delivery resolution.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ModerationPolicyEvaluator"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class ModerationPolicyEvaluator(TimeProvider? timeProvider = null)
{
    /// <summary>
    /// Time provider used to evaluate strike decay windows.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Evaluates the enforcement step and updated strike count for a moderation offense.
    /// </summary>
    /// <param name="policy">The static or escalating punishment policy to apply.</param>
    /// <param name="workspaceDefaultWarningDeliveryMode">The workspace fallback warning delivery mode.</param>
    /// <param name="existingRecord">The user's existing per-category strike record, if any.</param>
    /// <returns>A <see cref="ModerationPolicyDecision"/> describing the resolved action, delivery mode, and strike progression.</returns>
    public ModerationPolicyDecision Evaluate(
        ModerationPunishmentPolicy policy,
        WarningDeliveryMode workspaceDefaultWarningDeliveryMode,
        UserModerationRecord? existingRecord = null)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (policy.Mode == PunishmentMode.Static)
        {
            ModerationPunishmentStep staticStep = policy.StaticStep;
            WarningDeliveryMode staticDeliveryMode = staticStep.WarningDeliveryModeOverride
                ?? policy.WarningDeliveryMode
                ?? workspaceDefaultWarningDeliveryMode;

            return new()
            {
                SelectedStep = staticStep,
                ActionType = staticStep.ActionType,
                DurationSeconds = staticStep.DurationSeconds,
                SendWarning = staticStep.SendWarning && staticDeliveryMode != WarningDeliveryMode.Silent,
                WarningTemplate = staticStep.WarningTemplate,
                EffectiveWarningDeliveryMode = staticDeliveryMode,
                NewStrikeCount = existingRecord?.StrikeCount ?? 0,
                ShouldIncrementStrikes = false,
                StrikesDecayed = false,
            };
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool strikesDecayed = false;
        int newStrikeCount;

        if (existingRecord is null || existingRecord.StrikeCount <= 0)
        {
            newStrikeCount = 1;
        }
        else if (existingRecord.LastOffenseAtUtc is not DateTimeOffset lastOffenseAtUtc)
        {
            newStrikeCount = existingRecord.StrikeCount + 1;
        }
        else if (policy.StrikeDecayWindowSeconds > 0
            && (now - lastOffenseAtUtc) > TimeSpan.FromSeconds(policy.StrikeDecayWindowSeconds))
        {
            strikesDecayed = true;
            newStrikeCount = 1;
        }
        else
        {
            newStrikeCount = existingRecord.StrikeCount + 1;
        }

        ModerationPunishmentStep selectedStep = policy.EscalationSteps.Count > 0
            ? policy.EscalationSteps[Math.Min(newStrikeCount - 1, policy.EscalationSteps.Count - 1)]
            : policy.StaticStep;

        WarningDeliveryMode effectiveDeliveryMode = selectedStep.WarningDeliveryModeOverride
            ?? policy.WarningDeliveryMode
            ?? workspaceDefaultWarningDeliveryMode;

        return new()
        {
            SelectedStep = selectedStep,
            ActionType = selectedStep.ActionType,
            DurationSeconds = selectedStep.DurationSeconds,
            SendWarning = selectedStep.SendWarning && effectiveDeliveryMode != WarningDeliveryMode.Silent,
            WarningTemplate = selectedStep.WarningTemplate,
            EffectiveWarningDeliveryMode = effectiveDeliveryMode,
            NewStrikeCount = newStrikeCount,
            ShouldIncrementStrikes = true,
            StrikesDecayed = strikesDecayed,
        };
    }
}

/// <summary>
/// Represents the resolved action, warning delivery mode, and strike progression produced by <see cref="ModerationPolicyEvaluator"/>.
/// </summary>
public sealed record ModerationPolicyDecision
{
    /// <summary>
    /// Gets the selected punishment step from the evaluated policy.
    /// </summary>
    public ModerationPunishmentStep SelectedStep { get; init; } = new();

    /// <summary>
    /// Gets the resolved moderation action to execute.
    /// </summary>
    public ModerationActionType ActionType { get; init; }

    /// <summary>
    /// Gets the timeout duration in seconds when <see cref="ActionType"/> is <see cref="ModerationActionType.Timeout"/>.
    /// </summary>
    public int? DurationSeconds { get; init; }

    /// <summary>
    /// Gets a value indicating whether a warning should be delivered.
    /// </summary>
    public bool SendWarning { get; init; }

    /// <summary>
    /// Gets the optional custom warning template from the selected step.
    /// </summary>
    public string? WarningTemplate { get; init; }

    /// <summary>
    /// Gets the resolved warning delivery mode after applying step, policy, and workspace precedence.
    /// </summary>
    public WarningDeliveryMode EffectiveWarningDeliveryMode { get; init; }

    /// <summary>
    /// Gets the resulting strike count after evaluating the policy and decay window.
    /// </summary>
    public int NewStrikeCount { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user's persisted strike record should be updated with <see cref="NewStrikeCount"/>.
    /// </summary>
    public bool ShouldIncrementStrikes { get; init; }

    /// <summary>
    /// Gets a value indicating whether previously recorded strikes decayed past the policy decay window.
    /// </summary>
    public bool StrikesDecayed { get; init; }
}
