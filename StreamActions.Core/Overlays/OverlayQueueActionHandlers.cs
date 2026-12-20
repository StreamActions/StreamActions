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

using StreamActions.Common;
using StreamActions.Core.Triggers;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Action Block handler pausing the workspace overlay announcement queue (<c>overlay.pause_queue</c>).
/// </summary>
internal sealed class OverlayPauseQueueActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.pause_queue";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Pause Overlay Alert Queue";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayPauseQueue;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new(
            "reason",
            "Pause Reason",
            ActionInputKind.SelectList,
            IsRequired: false,
            DefaultValue: nameof(QueuePauseReason.SceneRule),
            AllowedValues:
            [
                nameof(QueuePauseReason.SceneRule),
                nameof(QueuePauseReason.Manual),
                nameof(QueuePauseReason.BurstShield),
                nameof(QueuePauseReason.NoVisibleRenderer),
            ]),
        new("channel", "Channel (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("duration", "Duration (optional, e.g. 5m)", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        QueuePauseReason reason = OverlayQueueActionParsing.ParsePauseReason(resolvedParameters.GetValueOrDefault("reason"));
        string? channel = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("channel"));
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;
        TimeSpan? duration = OverlayQueueActionParsing.ParseOptionalDuration(resolvedParameters.GetValueOrDefault("duration"));

        if (context.DryRun)
        {
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(ITimedAnnouncementQueueScheduler)) is ITimedAnnouncementQueueScheduler scheduler)
        {
            await scheduler.PauseQueueAsync(context.WorkspaceId, reason, scope, channel, duration, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is IAnnouncementQueueService queueService)
        {
            await queueService.SetHoldReasonAsync(context.WorkspaceId, reason, scope, channel, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
    }
}

/// <summary>
/// Action Block handler resuming the workspace overlay announcement queue (<c>overlay.resume_queue</c>).
/// </summary>
internal sealed class OverlayResumeQueueActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.resume_queue";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Resume Overlay Alert Queue";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayResumeQueue;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new(
            "reason",
            "Pause Reason",
            ActionInputKind.SelectList,
            IsRequired: false,
            DefaultValue: nameof(QueuePauseReason.SceneRule),
            AllowedValues:
            [
                nameof(QueuePauseReason.SceneRule),
                nameof(QueuePauseReason.Manual),
                nameof(QueuePauseReason.BurstShield),
                nameof(QueuePauseReason.NoVisibleRenderer),
            ]),
        new("channel", "Channel (optional)", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        QueuePauseReason reason = OverlayQueueActionParsing.ParsePauseReason(resolvedParameters.GetValueOrDefault("reason"));
        string? channel = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("channel"));
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;

        if (context.DryRun)
        {
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(ITimedAnnouncementQueueScheduler)) is ITimedAnnouncementQueueScheduler scheduler)
        {
            await scheduler.ResumeQueueAsync(context.WorkspaceId, reason, scope, channel, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is IAnnouncementQueueService queueService)
        {
            await queueService.ClearHoldReasonAsync(context.WorkspaceId, reason, scope, channel, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
    }
}

/// <summary>
/// Shared parameter parsing helpers for <c>overlay.pause_queue</c> and <c>overlay.resume_queue</c>.
/// </summary>
internal static class OverlayQueueActionParsing
{
    /// <summary>
    /// Parses a <see cref="QueuePauseReason"/> string, defaulting to <see cref="QueuePauseReason.SceneRule"/> when omitted.
    /// </summary>
    public static QueuePauseReason ParsePauseReason(string? rawReason)
    {
        if (string.IsNullOrWhiteSpace(rawReason))
        {
            return QueuePauseReason.SceneRule;
        }

        string trimmed = rawReason.Trim();
        return Enum.TryParse(trimmed, ignoreCase: true, out QueuePauseReason parsed)
            && Enum.IsDefined(parsed)
            && parsed != QueuePauseReason.None
            ? parsed
            : throw new ArgumentOutOfRangeException(
                nameof(rawReason),
                rawReason,
                $"Invalid QueuePauseReason '{trimmed}'.");
    }

    /// <summary>
    /// Trims an optional channel parameter, returning <see langword="null"/> when blank.
    /// </summary>
    public static string? NormalizeOptionalChannel(string? rawChannel) =>
        string.IsNullOrWhiteSpace(rawChannel) ? null : rawChannel.Trim();

    /// <summary>
    /// Parses an optional positive duration string via <see cref="Util.DurationStringToTimeSpan"/>.
    /// </summary>
    public static TimeSpan? ParseOptionalDuration(string? rawDuration)
    {
        if (string.IsNullOrWhiteSpace(rawDuration))
        {
            return null;
        }

        TimeSpan parsed = Util.DurationStringToTimeSpan(rawDuration.Trim());
        return parsed > TimeSpan.Zero
            ? parsed
            : throw new ArgumentOutOfRangeException(
                nameof(rawDuration),
                rawDuration,
                "Duration must be positive.");
    }
}
