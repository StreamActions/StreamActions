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

using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Migration.Importers;

/// <summary>
/// Imports Nightbot JSON command and timer exports.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
public sealed class NightbotImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer) : IBotMigrationImporter
{
    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.Nightbot;

    /// <inheritdoc/>
    public async ValueTask<BotMigrationPlan> PreviewAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string platformId = ThirdPartyImporterSupport.NormalizePlatformId(request.DefaultPlatformId);
        using JsonDocument doc = await ThirdPartyImporterSupport.ParseJsonDocumentAsync(request, cancellationToken).ConfigureAwait(false);

        List<ImportedCommandPlan> commands = [];
        List<ImportedTimerPlan> timers = [];
        List<ImportedCounterPlan> counters = [];
        List<ImportedSecretPlan> secrets = [];
        List<BotMigrationDiagnostic> diagnostics = [];
        HashSet<string> emittedSecrets = new(StringComparer.OrdinalIgnoreCase);

        JsonElement root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            if (LooksLikeTimerArray(root))
            {
                this.ParseTimers(root, platformId, timers, diagnostics, secrets, emittedSecrets);
            }
            else
            {
                this.ParseCommands(root, platformId, commands, counters, diagnostics, secrets, emittedSecrets);
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (ThirdPartyImporterSupport.TryGetProperty(root, "commands", out JsonElement cmdsElem) && cmdsElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseCommands(cmdsElem, platformId, commands, counters, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "timers", out JsonElement timersElem) && timersElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseTimers(timersElem, platformId, timers, diagnostics, secrets, emittedSecrets);
            }
        }
        else
        {
            diagnostics.Add(new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.MalformedRow,
                "Nightbot export root JSON value must be an object or array."));
        }

        return new BotMigrationPlan(
            Source: LegacyBotSource.Nightbot,
            SourceLabel: "Nightbot (JSON)",
            Commands: commands.AsReadOnly(),
            Timers: timers.AsReadOnly(),
            Counters: counters.AsReadOnly(),
            Quotes: [],
            Secrets: secrets.AsReadOnly(),
            Viewers: [],
            Ranks: [],
            KeyValues: [],
            ActionBlocks: [],
            Diagnostics: diagnostics.AsReadOnly(),
            SkippedTables: []);
    }

    /// <summary>
    /// Parses a Nightbot command array into <see cref="ImportedCommandPlan"/> and bound <see cref="ImportedCounterPlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of command objects.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="counters">Destination counter plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseCommands(
        JsonElement array,
        string platformId,
        List<ImportedCommandPlan> commands,
        List<ImportedCounterPlan> counters,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        foreach (JsonElement cmd in array.EnumerateArray())
        {
            if (cmd.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string trigger = ThirdPartyImporterSupport.NormalizeTrigger(
                ThirdPartyImporterSupport.GetString(cmd, "name", "command", "trigger"));
            if (string.IsNullOrWhiteSpace(trigger))
            {
                continue;
            }

            string rawMessage = ThirdPartyImporterSupport.GetString(cmd, "message", "response", "text") ?? string.Empty;
            string itemKey = $"command:{trigger}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                trigger,
                rawMessage,
                LegacyBotSource.Nightbot,
                platformId,
                itemKey,
                tagConverter,
                slashCommandAnalyzer,
                diagnostics,
                secrets,
                emittedSecrets);

            PlatformUserDesignations designations = ThirdPartyImporterSupport.MapPermissionString(
                ThirdPartyImporterSupport.GetString(cmd, "userLevel", "permission"));
            if (outcome.SlashResult.IsPrivileged && outcome.SlashResult.BroadcasterOnly)
            {
                designations = PlatformUserDesignations.Broadcaster;
            }

            int coolDown = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "coolDown", "cooldown") ?? 0);
            long count = Math.Max(0L, ThirdPartyImporterSupport.GetInt64(cmd, "count") ?? 0L);
            bool usesCountTag = rawMessage.Contains("$(count", StringComparison.OrdinalIgnoreCase);
            string? boundCounterName = null;
            CounterUsageBehavior counterBehavior = CounterUsageBehavior.None;

            if (count > 0 || usesCountTag)
            {
                boundCounterName = trigger;
                counterBehavior = usesCountTag ? CounterUsageBehavior.IncrementOnUse : CounterUsageBehavior.ReadOnly;
                counters.Add(new ImportedCounterPlan(
                    ItemKey: $"counter:nightbot:{trigger}",
                    CounterName: trigger,
                    Value: count,
                    ScopeMode: CounterScopeMode.Global));
            }

            bool enabled = ThirdPartyImporterSupport.GetBoolean(cmd, "enabled", "isEnabled") ?? true;
            IReadOnlyList<string> aliases = ThirdPartyImporterSupport.NormalizeAliases(
                ThirdPartyImporterSupport.GetStringList(cmd, "aliases", "alias"),
                trigger);
            bool promote = outcome.SlashResult.IsPrivileged;
            IReadOnlyList<ActionBlock>? promotedBlocks = promote
                ? ThirdPartyImporterSupport.BuildSlashActionBlocks(outcome.SlashResult)
                : null;

            commands.Add(new ImportedCommandPlan(
                ItemKey: itemKey,
                Trigger: trigger,
                ResponseTemplate: outcome.ConvertedTemplate,
                Aliases: aliases,
                GlobalCooldownSeconds: coolDown,
                RequiredDesignations: designations,
                IsEnabled: enabled,
                LockModeratorEdits: outcome.TagResult.LockModeratorEdits,
                StreamStatusRequirement: outcome.TagResult.StreamStatusRequirement,
                AllowedUsers: outcome.TagResult.AllowedUsers.Count > 0 ? outcome.TagResult.AllowedUsers : null,
                AllowedGames: outcome.TagResult.AllowedGames.Count > 0 ? outcome.TagResult.AllowedGames : null,
                MinRequiredArgs: outcome.TagResult.MinRequiredArgs,
                BoundCounterName: boundCounterName,
                BoundCounterScopeMode: boundCounterName is not null ? CounterScopeMode.Global : null,
                CounterUsageBehavior: counterBehavior,
                PromoteToActionBlock: promote,
                RequiredActionPermissionKey: outcome.SlashResult.RequiredPermissionKey,
                BroadcasterOnly: outcome.SlashResult.BroadcasterOnly,
                PromotedActionBlocks: promotedBlocks,
                Diagnostics: outcome.CommandDiagnostics.Count > 0 ? outcome.CommandDiagnostics : null,
                OriginalTemplate: rawMessage));
        }
    }

    /// <summary>
    /// Parses a Nightbot timer array into <see cref="ImportedTimerPlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of timer objects.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="timers">Destination timer plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseTimers(
        JsonElement array,
        string platformId,
        List<ImportedTimerPlan> timers,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        int index = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string rawMessage = ThirdPartyImporterSupport.GetString(item, "message", "response", "text") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawMessage))
            {
                continue;
            }

            string name = ThirdPartyImporterSupport.GetString(item, "name")
                ?? string.Create(CultureInfo.InvariantCulture, $"timer_{index}");
            string itemKey = $"timer:nightbot:{name.Trim()}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                $"timer_{index}",
                rawMessage,
                LegacyBotSource.Nightbot,
                platformId,
                itemKey,
                tagConverter,
                slashCommandAnalyzer,
                diagnostics,
                secrets,
                emittedSecrets);

            int? intervalSeconds = ThirdPartyImporterSupport.GetInt32(item, "intervalSeconds");
            int resolvedInterval = intervalSeconds.HasValue
                ? Math.Max(10, intervalSeconds.Value)
                : Math.Max(10, (ThirdPartyImporterSupport.GetInt32(item, "interval") ?? 15) * 60);
            int chatLines = Math.Max(0, ThirdPartyImporterSupport.GetInt32(item, "chatLines", "lines") ?? 0);
            bool enabled = ThirdPartyImporterSupport.GetBoolean(item, "enabled", "isEnabled") ?? true;
            string aliasTrigger = ThirdPartyImporterSupport.NormalizeTrigger(
                ThirdPartyImporterSupport.GetString(item, "alias"));

            timers.Add(new ImportedTimerPlan(
                ItemKey: itemKey,
                PoolName: string.IsNullOrWhiteSpace(name) ? "Nightbot Timers" : name.Trim(),
                MessageTemplate: outcome.ConvertedTemplate,
                IntervalSeconds: resolvedInterval,
                MinChatLinesThreshold: chatLines,
                IsEnabled: enabled,
                CommandTrigger: string.IsNullOrWhiteSpace(aliasTrigger) ? null : aliasTrigger,
                OriginalTemplate: rawMessage));
            index++;
        }
    }

    /// <summary>
    /// Heuristically checks whether a bare JSON array contains Nightbot timer objects rather than command objects.
    /// </summary>
    /// <param name="array">Bare root JSON array.</param>
    /// <returns><see langword="true"/> when elements resemble timers; otherwise, <see langword="false"/>.</returns>
    private static bool LooksLikeTimerArray(JsonElement array)
    {
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            return ThirdPartyImporterSupport.TryGetProperty(item, "interval", out _)
                || ThirdPartyImporterSupport.TryGetProperty(item, "chatLines", out _);
        }

        return false;
    }
}
