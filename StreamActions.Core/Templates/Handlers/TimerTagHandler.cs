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

using StreamActions.Core.Timers;

namespace StreamActions.Core.Templates.Handlers;

/// <summary>
/// Handles the <c>{timer "&lt;nameOrSlug&gt;"}</c> AST tag by resolving the named workspace countdown timer
/// from <see cref="ICountdownTimerService"/> and returning its formatted live display text.
/// </summary>
/// <example>
/// <code>{timer "launch"}</code>
/// <code>{timer "subathon-goal"}</code>
/// </example>
public sealed class TimerTagHandler : ICommandTagHandler
{
    /// <inheritdoc />
    public string TagName => "timer";

    /// <inheritdoc />
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);
        cancellationToken.ThrowIfCancellationRequested();

        if (unevaluatedArgs.Count == 0)
        {
            return TagResult.Incomplete;
        }

        ICountdownTimerService? timerService = context.GetService<ICountdownTimerService>();
        if (timerService is null)
        {
            return TagResult.Incomplete;
        }

        TagResult nameResult = await unevaluatedArgs[0].EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
        if (!nameResult.IsComplete || string.IsNullOrWhiteSpace(nameResult.Value))
        {
            return TagResult.Incomplete;
        }

        CountdownTimerSnapshot? snapshot = await timerService
            .GetTimerAsync(context.WorkspaceId, nameResult.Value.Trim(), cancellationToken)
            .ConfigureAwait(false);

        return snapshot is null
            ? TagResult.Incomplete
            : TagResult.Complete(snapshot.FormattedDisplayText);
    }
}
