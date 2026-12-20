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
using StreamActions.Core.Security;

namespace StreamActions.Web.Search;

/// <summary>
/// Built-in <see cref="IWorkspaceSearchProvider"/> searching custom workspace chat and slash commands,
/// timer-bound chat commands, and registered built-in commands.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="CommandsSearchProvider"/> class.
/// </remarks>
/// <param name="commandRepository">Optional custom command repository.</param>
/// <param name="builtInCommandRegistry">Optional built-in command registry.</param>
/// <param name="timerRepository">Optional timer repository for timer-bound custom commands.</param>
internal sealed class CommandsSearchProvider(
    ICommandRepository? commandRepository = null,
    IBuiltInCommandRegistry? builtInCommandRegistry = null,
    ITimerRepository? timerRepository = null) : IWorkspaceSearchProvider
{
    /// <summary>
    /// Redactor used to scrub secret tokens from command routine text before matching.
    /// </summary>
    private static readonly SecretRedactor _secretRedactor = new();

    /// <summary>
    /// Optional command repository providing workspace custom commands.
    /// </summary>
    private readonly ICommandRepository? _commandRepository = commandRepository;

    /// <summary>
    /// Optional registry providing built-in commands.
    /// </summary>
    private readonly IBuiltInCommandRegistry? _builtInCommandRegistry = builtInCommandRegistry;

    /// <summary>
    /// Optional timer repository providing timer-bound commands.
    /// </summary>
    private readonly ITimerRepository? _timerRepository = timerRepository;

    /// <inheritdoc />
    public string ProviderId => "commands";

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceSearchResultItem>> SearchAsync(
        WorkspaceSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.QueryText)
            || (this._commandRepository is null && this._builtInCommandRegistry is null && this._timerRepository is null))
        {
            return [];
        }

        string needle = query.QueryText.Trim();
        List<WorkspaceSearchResultItem> matches = [];

        if (this._commandRepository is not null && query.WorkspaceId != Guid.Empty)
        {
            IReadOnlyList<CustomCommand> commands = await this._commandRepository
                .GetCommandsAsync(query.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (CustomCommand cmd in commands)
            {
                bool triggerMatches = cmd.Trigger.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool aliasMatches = cmd.AliasesJson.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool counterMatches = !string.IsNullOrWhiteSpace(cmd.BoundCounterName)
                    && cmd.BoundCounterName.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool routineMatches = MatchesCustomCommandRoutine(cmd.RoutineJson, needle);

                if (!triggerMatches && !aliasMatches && !counterMatches && !routineMatches)
                {
                    continue;
                }

                double score = string.Equals(cmd.Trigger, needle, StringComparison.OrdinalIgnoreCase)
                    ? 9.0d
                    : triggerMatches ? 6.0d : 3.0d;

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: cmd.Trigger,
                    Subtitle: cmd.IsEnabled ? "Custom Command (Enabled)" : "Custom Command (Disabled)",
                    Route: $"/commands?q={Uri.EscapeDataString(cmd.Trigger)}",
                    Icon: "terminal",
                    Category: "Commands",
                    RelevanceScore: score,
                    BreadcrumbSegments: ["Commands", "Custom Commands", cmd.Trigger],
                    RequiredPermission: BuiltInPermissionKeys.UiCommandsView,
                    IsRootScope: false));
            }
        }

        if (this._timerRepository is not null && query.WorkspaceId != Guid.Empty)
        {
            IReadOnlyList<WorkspaceTimer> timers = await this._timerRepository
                .GetTimersAsync(query.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            string normalizedNeedle = BuiltInCommandRegistry.NormalizeTrigger(needle);
            foreach (WorkspaceTimer timer in timers)
            {
                string normalizedTrigger = BuiltInCommandRegistry.NormalizeTrigger(timer.CommandTrigger);
                if (string.IsNullOrEmpty(normalizedTrigger))
                {
                    continue;
                }

                string displayTrigger = $"!{normalizedTrigger}";
                bool triggerMatches = displayTrigger.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(normalizedNeedle)
                        && normalizedTrigger.Contains(normalizedNeedle, StringComparison.OrdinalIgnoreCase));
                bool poolMatches = timer.PoolName.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool routineMatches = MatchesCustomCommandRoutine(timer.RoutineJson, needle);

                if (!triggerMatches && !poolMatches && !routineMatches)
                {
                    continue;
                }

                bool exactMatch = string.Equals(displayTrigger, needle, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(normalizedNeedle)
                        && string.Equals(normalizedTrigger, normalizedNeedle, StringComparison.OrdinalIgnoreCase));
                double score = exactMatch ? 9.0d : triggerMatches ? 6.0d : 3.0d;

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: displayTrigger,
                    Subtitle: timer.IsCommandEnabled
                        ? $"Timer Command ({timer.PoolName} · Enabled)"
                        : $"Timer Command ({timer.PoolName} · Disabled)",
                    Route: "/timers",
                    Icon: "terminal",
                    Category: "Commands",
                    RelevanceScore: score,
                    BreadcrumbSegments: ["Commands", "Timers", displayTrigger],
                    RequiredPermission: BuiltInPermissionKeys.UiTimersView,
                    IsRootScope: false));
            }
        }

        if (this._builtInCommandRegistry is not null)
        {
            IReadOnlyCollection<BuiltInCommandRegistration> builtIns = this._builtInCommandRegistry.GetAll();
            string normalizedNeedle = BuiltInCommandRegistry.NormalizeTrigger(needle);
            string strippedSubNeedle = normalizedNeedle.StartsWith("bot ", StringComparison.OrdinalIgnoreCase)
                ? normalizedNeedle[4..].TrimStart()
                : normalizedNeedle;

            foreach (BuiltInCommandRegistration registration in builtIns)
            {
                string trigger = registration.OptionalTopLevelTriggers.Count > 0
                    ? $"!{registration.OptionalTopLevelTriggers[0]}"
                    : $"!bot {registration.DefaultSubCommandTrigger}";

                bool triggerMatches = trigger.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(strippedSubNeedle)
                        && (registration.DefaultSubCommandTrigger.Contains(strippedSubNeedle, StringComparison.OrdinalIgnoreCase)
                            || registration.SubCommandTriggers.Any(t => t.Contains(strippedSubNeedle, StringComparison.OrdinalIgnoreCase))))
                    || (!string.IsNullOrEmpty(normalizedNeedle)
                        && (registration.OptionalTopLevelTriggers.Any(t => t.Contains(normalizedNeedle, StringComparison.OrdinalIgnoreCase))
                            || registration.AllTopLevelCandidateTriggers.Any(t => t.Contains(normalizedNeedle, StringComparison.OrdinalIgnoreCase))));
                bool nameMatches = registration.CommandId.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool descriptionMatches = !string.IsNullOrWhiteSpace(registration.Description)
                    && registration.Description.Contains(needle, StringComparison.OrdinalIgnoreCase);

                if (!triggerMatches && !nameMatches && !descriptionMatches)
                {
                    continue;
                }

                bool exactMatch = string.Equals(trigger, needle, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(registration.CommandId, needle, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(strippedSubNeedle)
                        && string.Equals(registration.DefaultSubCommandTrigger, strippedSubNeedle, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(normalizedNeedle)
                        && registration.OptionalTopLevelTriggers.Any(t => string.Equals(t, normalizedNeedle, StringComparison.OrdinalIgnoreCase)));

                double score = exactMatch
                    ? 8.5d
                    : (triggerMatches || nameMatches) ? 5.5d : 2.5d;

                string? handlerPermission = !string.IsNullOrWhiteSpace(registration.RequiredPermissionKey)
                    ? registration.RequiredPermissionKey
                    : registration.Handler?.RequiredPermissionKey;
                string requiredPermission = !string.IsNullOrWhiteSpace(handlerPermission)
                    ? handlerPermission
                    : BuiltInPermissionKeys.UiCommandsView;

                string subtitle = !string.IsNullOrWhiteSpace(registration.Description)
                    ? $"Built-In Command ({registration.CommandId}) - {registration.Description}"
                    : $"Built-In Command ({registration.CommandId})";

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: trigger,
                    Subtitle: subtitle,
                    Route: $"/commands?tab=builtin&q={Uri.EscapeDataString(trigger)}",
                    Icon: "terminal",
                    Category: "Commands",
                    RelevanceScore: score,
                    BreadcrumbSegments: ["Commands", "Built-In Commands", trigger],
                    RequiredPermission: requiredPermission,
                    IsRootScope: false));
            }
        }

        return [.. matches.OrderByDescending(static r => r.RelevanceScore).Take(query.MaxResults)];
    }

    /// <summary>
    /// Determines whether a custom command's serialized routine contains non-secret response text matching <paramref name="needle"/>.
    /// </summary>
    /// <param name="routineJson">The serialized routine JSON or plain-text response.</param>
    /// <param name="needle">The trimmed search query text.</param>
    /// <returns><see langword="true"/> if a redacted chat response template matches <paramref name="needle"/>; otherwise, <see langword="false"/>.</returns>
    private static bool MatchesCustomCommandRoutine(string? routineJson, string needle)
    {
        if (string.IsNullOrWhiteSpace(routineJson))
        {
            return false;
        }

        string trimmed = routineJson.Trim();
        if (string.Equals(trimmed, "{}", StringComparison.Ordinal))
        {
            return false;
        }

        CommandRoutine routine = CommandRoutine.Parse(trimmed);
        foreach (string message in routine.GetChatMessages())
        {
            string? redacted = _secretRedactor.Redact(message);
            if (!string.IsNullOrWhiteSpace(redacted)
                && redacted.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
