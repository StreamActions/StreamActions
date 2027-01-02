/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Migration.Importers;

/// <summary>
/// Imports Mix It Up <c>.miu</c> and JSON backups containing commands, action trees, timers, quotes, counters, currency balances, and ranks.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
public sealed class MixItUpImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer) : IBotMigrationImporter
{
    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.MixItUp;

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
        List<ImportedQuotePlan> quotes = [];
        List<ImportedSecretPlan> secrets = [];
        List<ImportedViewerProfilePlan> viewers = [];
        List<ImportedRankTierPlan> ranks = [];
        List<BotMigrationDiagnostic> diagnostics = [];
        HashSet<string> emittedSecrets = new(StringComparer.OrdinalIgnoreCase);

        JsonElement root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            this.ParseCommandsArray(root, platformId, commands, diagnostics, secrets, emittedSecrets);
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (ThirdPartyImporterSupport.TryGetProperty(root, "commands", out JsonElement cmdsElem) && cmdsElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseCommandsArray(cmdsElem, platformId, commands, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "timers", out JsonElement timersElem) && timersElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseTimers(timersElem, platformId, timers, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "quotes", out JsonElement quotesElem) && quotesElem.ValueKind == JsonValueKind.Array)
            {
                ParseQuotes(quotesElem, quotes);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "counters", out JsonElement countersElem))
            {
                ThirdPartyImporterSupport.ParseCountersElement(countersElem, "mixitup", counters);
            }

            if (ThirdPartyImporterSupport.TryGetAnyProperty(root, out JsonElement viewersElem, "currency", "users", "viewers"))
            {
                ParseViewers(viewersElem, platformId, viewers);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "ranks", out JsonElement ranksElem) && ranksElem.ValueKind == JsonValueKind.Array)
            {
                ParseRanks(ranksElem, ranks);
            }
        }
        else
        {
            diagnostics.Add(new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.MalformedRow,
                "Mix It Up backup root JSON value must be an object or array."));
        }

        return new BotMigrationPlan(
            Source: LegacyBotSource.MixItUp,
            SourceLabel: "Mix It Up (.miu)",
            Commands: commands.AsReadOnly(),
            Timers: timers.AsReadOnly(),
            Counters: counters.AsReadOnly(),
            Quotes: quotes.AsReadOnly(),
            Secrets: secrets.AsReadOnly(),
            Viewers: viewers.AsReadOnly(),
            Ranks: ranks.AsReadOnly(),
            KeyValues: [],
            ActionBlocks: [],
            Diagnostics: diagnostics.AsReadOnly(),
            SkippedTables: []);
    }

    /// <summary>
    /// Parses a JSON array of Mix It Up command objects into <see cref="ImportedCommandPlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of commands.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseCommandsArray(
        JsonElement array,
        string platformId,
        List<ImportedCommandPlan> commands,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        foreach (JsonElement cmd in array.EnumerateArray())
        {
            if (cmd.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            List<string> rawTriggers = ThirdPartyImporterSupport.GetStringList(cmd, "triggers", "trigger", "command", "name");
            if (rawTriggers.Count == 0)
            {
                continue;
            }

            string trigger = ThirdPartyImporterSupport.NormalizeTrigger(rawTriggers[0]);
            if (string.IsNullOrWhiteSpace(trigger))
            {
                continue;
            }

            string itemKey = $"command:{trigger}";
            List<string> rawAliases = [.. rawTriggers.Skip(1)];
            rawAliases.AddRange(ThirdPartyImporterSupport.GetStringList(cmd, "aliases", "alias"));
            IReadOnlyList<string> aliases = ThirdPartyImporterSupport.NormalizeAliases(rawAliases, trigger);

            CommandActionState state = new(trigger, platformId, itemKey);
            if (ThirdPartyImporterSupport.TryGetProperty(cmd, "actions", out JsonElement actionsElem) && actionsElem.ValueKind == JsonValueKind.Array)
            {
                this.MapActions(actionsElem, state, state.Blocks, planDiagnostics, secrets, emittedSecrets);
            }
            else
            {
                string? rawInline = ThirdPartyImporterSupport.GetString(cmd, "response", "message", "text");
                if (!string.IsNullOrWhiteSpace(rawInline))
                {
                    this.MapChatMessage(rawInline, isWhisper: false, state, state.Blocks, planDiagnostics, secrets, emittedSecrets);
                }
            }

            bool isSimpleSingleChat = state.Blocks.Count == 1
                && state.Blocks[0] is SendMessageActionBlock
                && !state.HasPrivilegedSlash
                && !state.RequiresActionBlockUpgrade;

            PlatformUserDesignations designations = ThirdPartyImporterSupport.MapPermissionString(
                ThirdPartyImporterSupport.GetString(cmd, "permission", "role", "userLevel"));
            if (state.BroadcasterOnly)
            {
                designations = PlatformUserDesignations.Broadcaster;
            }

            int globalCooldown = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldown", "cooldown") ?? 0);
            int userCooldown = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "userCooldown") ?? 0);
            long cost = Math.Max(0L, ThirdPartyImporterSupport.GetInt64(cmd, "cost", "currencyCost") ?? 0L);
            bool enabled = ThirdPartyImporterSupport.GetBoolean(cmd, "isEnabled", "enabled") ?? true;
            bool promote = !isSimpleSingleChat && state.Blocks.Count > 0;

            commands.Add(new ImportedCommandPlan(
                ItemKey: itemKey,
                Trigger: trigger,
                ResponseTemplate: state.FirstConvertedMessage ?? string.Empty,
                Aliases: aliases,
                GlobalCooldownSeconds: globalCooldown,
                UserCooldownSeconds: userCooldown,
                CostPoints: cost,
                RequiredDesignations: designations,
                IsEnabled: enabled,
                LockModeratorEdits: state.LockModeratorEdits,
                StreamStatusRequirement: state.StreamStatusRequirement,
                DeliveryMode: state.FirstDeliveryMode,
                PromoteToActionBlock: promote,
                RequiredActionPermissionKey: state.RequiredPermissionKey,
                BroadcasterOnly: state.BroadcasterOnly,
                PromotedActionBlocks: promote ? state.Blocks.AsReadOnly() : null,
                Diagnostics: state.CommandDiagnostics.Count > 0 ? state.CommandDiagnostics.AsReadOnly() : null,
                OriginalTemplate: state.FirstOriginalMessage ?? state.FirstConvertedMessage));
        }
    }

    /// <summary>
    /// Recursively maps a Mix It Up action array (supporting full <c>$type</c> names and short names) into <see cref="ActionBlock"/> steps.
    /// </summary>
    /// <param name="actionsArray">JSON array of Mix It Up actions.</param>
    /// <param name="state">Per-command accumulator state.</param>
    /// <param name="target">Target list receiving mapped Action Blocks.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void MapActions(
        JsonElement actionsArray,
        CommandActionState state,
        List<ActionBlock> target,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        foreach (JsonElement action in actionsArray.EnumerateArray())
        {
            if (action.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string rawType = ThirdPartyImporterSupport.GetString(action, "$type", "type", "actionType") ?? string.Empty;
            string upperType = rawType.ToUpperInvariant();

            if (upperType.Contains("CHATACTION", StringComparison.Ordinal) || upperType.Equals("CHAT", StringComparison.Ordinal))
            {
                string rawMessage = ThirdPartyImporterSupport.GetString(action, "chatMessage", "message", "text") ?? string.Empty;
                bool isWhisper = !string.IsNullOrWhiteSpace(ThirdPartyImporterSupport.GetString(action, "whisperTarget"))
                    || (ThirdPartyImporterSupport.GetBoolean(action, "isWhisper") ?? false);
                this.MapChatMessage(rawMessage, isWhisper, state, target, planDiagnostics, secrets, emittedSecrets);
                continue;
            }

            if (upperType.Contains("WAITACTION", StringComparison.Ordinal)
                || upperType.Equals("WAIT", StringComparison.Ordinal)
                || upperType.Equals("DELAY", StringComparison.Ordinal))
            {
                int durationMs = ThirdPartyImporterSupport.ParseDelayMilliseconds(
                    action,
                    ["durationMs", "delayMs"],
                    ["amount", "seconds", "waitTime"],
                    defaultMs: 1000);
                target.Add(new DelayActionBlock(durationMs));
                continue;
            }

            if (upperType.Contains("CONDITIONALACTION", StringComparison.Ordinal)
                || upperType.Equals("CONDITIONAL", StringComparison.Ordinal))
            {
                target.Add(this.MapConditionalAction(action, state, planDiagnostics, secrets, emittedSecrets));
                continue;
            }

            if (upperType.Contains("WEBREQUESTACTION", StringComparison.Ordinal)
                || upperType.Equals("WEBREQUEST", StringComparison.Ordinal))
            {
                string rawUrl = ThirdPartyImporterSupport.GetString(action, "url", "requestUrl") ?? string.Empty;
                TemplateConversionOutcome urlOutcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                    state.Trigger,
                    rawUrl,
                    LegacyBotSource.MixItUp,
                    state.PlatformId,
                    state.ItemKey,
                    tagConverter,
                    slashCommandAnalyzer,
                    planDiagnostics,
                    secrets,
                    emittedSecrets);
                state.CommandDiagnostics.AddRange(urlOutcome.CommandDiagnostics);

                string method = (ThirdPartyImporterSupport.GetString(action, "httpMethod", "method") ?? "GET").Trim().ToUpperInvariant();
                Dictionary<string, string> parameters = new(StringComparer.Ordinal)
                {
                    ["url"] = urlOutcome.ConvertedTemplate,
                    ["method"] = method,
                };

                string? body = ThirdPartyImporterSupport.GetString(action, "body", "requestBody");
                if (!string.IsNullOrEmpty(body))
                {
                    parameters["body"] = body;
                }

                string? contentType = ThirdPartyImporterSupport.GetString(action, "contentType");
                if (!string.IsNullOrWhiteSpace(contentType))
                {
                    parameters["contentType"] = contentType.Trim();
                }

                target.Add(new PlatformActionBlock("core.http.request", parameters));
                continue;
            }

            if (upperType.Contains("SOUNDACTION", StringComparison.Ordinal)
                || upperType.Equals("SOUND", StringComparison.Ordinal))
            {
                string? mediaFile = ThirdPartyImporterSupport.GetString(action, "filePath", "filepath", "soundFile", "mediaFile", "media_file");
                string? message = ThirdPartyImporterSupport.GetString(action, "message", "name");
                Dictionary<string, string> parameters = new(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(mediaFile))
                {
                    parameters["media_file"] = mediaFile.Trim();
                }

                parameters["message"] = string.IsNullOrWhiteSpace(message)
                    ? mediaFile?.Trim() ?? "Sound alert"
                    : message.Trim();

                double? volume = ThirdPartyImporterSupport.GetDouble(action, "volume");
                if (volume.HasValue)
                {
                    parameters["volume"] = volume.Value.ToString(CultureInfo.InvariantCulture);
                }

                double? durationSeconds = ThirdPartyImporterSupport.GetDouble(action, "durationSeconds", "duration_seconds");
                if (durationSeconds.HasValue)
                {
                    parameters["duration_seconds"] = durationSeconds.Value.ToString(CultureInfo.InvariantCulture);
                }

                target.Add(new PlatformActionBlock("overlay.trigger_custom_alert", parameters));
                continue;
            }

            if (upperType.Contains("STREAMINGSOFTWAREACTION", StringComparison.Ordinal)
                || upperType.Contains("OBS", StringComparison.Ordinal))
            {
                string sceneName = ThirdPartyImporterSupport.GetString(action, "sceneName", "scene", "name") ?? string.Empty;
                target.Add(new PlatformActionBlock(
                    "obs.switch_scene",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["sceneName"] = sceneName,
                    }));
                continue;
            }

            if (upperType.Contains("COUNTERACTION", StringComparison.Ordinal)
                || upperType.Equals("COUNTER", StringComparison.Ordinal))
            {
                string counterName = ThirdPartyImporterSupport.GetString(action, "counterName", "name", "counter") ?? string.Empty;
                long delta = ThirdPartyImporterSupport.GetInt64(action, "amount", "delta", "value") ?? 1L;
                target.Add(new PlatformActionBlock(
                    "core.counter.increment",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["name"] = counterName,
                        ["delta"] = delta.ToString(CultureInfo.InvariantCulture),
                    }));
                continue;
            }

            BotMigrationDiagnostic diag = new(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.UnsupportedItem,
                $"Unsupported Mix It Up action '{(string.IsNullOrWhiteSpace(rawType) ? "unknown" : rawType)}' skipped.",
                SourceKey: state.ItemKey);
            state.CommandDiagnostics.Add(diag);
            planDiagnostics.Add(diag);
        }
    }

    /// <summary>
    /// Converts a Mix It Up chat action into a <see cref="SendMessageActionBlock"/> or promoted privileged slash command steps.
    /// </summary>
    /// <param name="rawMessage">Raw message template.</param>
    /// <param name="isWhisper">Whether the message should be delivered as a whisper.</param>
    /// <param name="state">Per-command accumulator state.</param>
    /// <param name="target">Target list receiving mapped Action Blocks.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void MapChatMessage(
        string rawMessage,
        bool isWhisper,
        CommandActionState state,
        List<ActionBlock> target,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            state.Trigger,
            rawMessage,
            LegacyBotSource.MixItUp,
            state.PlatformId,
            state.ItemKey,
            tagConverter,
            slashCommandAnalyzer,
            planDiagnostics,
            secrets,
            emittedSecrets);

        state.RecordOutcome(outcome, isWhisper ? CommandDeliveryMode.Whisper : CommandDeliveryMode.Chat);
        if (outcome.SlashResult.IsPrivileged)
        {
            state.HasPrivilegedSlash = true;
            state.RequiredPermissionKey ??= outcome.SlashResult.RequiredPermissionKey;
            state.BroadcasterOnly |= outcome.SlashResult.BroadcasterOnly;
            target.AddRange(ThirdPartyImporterSupport.BuildSlashActionBlocks(outcome.SlashResult));
        }
        else
        {
            target.Add(new SendMessageActionBlock(
                outcome.ConvertedTemplate,
                DeliveryMode: isWhisper ? CommandDeliveryMode.Whisper : CommandDeliveryMode.Chat));
        }
    }

    /// <summary>
    /// Maps a Mix It Up conditional action into an <see cref="IfActionBlock"/>.
    /// </summary>
    /// <param name="action">Conditional action JSON object.</param>
    /// <param name="state">Per-command accumulator state.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    /// <returns>The constructed <see cref="IfActionBlock"/>.</returns>
    private IfActionBlock MapConditionalAction(
        JsonElement action,
        CommandActionState state,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        List<ActionBlockConditionClause> clauses = [];
        if (ThirdPartyImporterSupport.TryGetProperty(action, "clauses", out JsonElement clausesElem) && clausesElem.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement clauseElem in clausesElem.EnumerateArray())
            {
                if (clauseElem.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string rawLeft = ThirdPartyImporterSupport.GetString(clauseElem, "value1", "left", "variable") ?? string.Empty;
                string rawRight = ThirdPartyImporterSupport.GetString(clauseElem, "value2", "right", "value") ?? string.Empty;
                string rawOp = ThirdPartyImporterSupport.GetString(clauseElem, "comparisionType", "comparisonType", "operator", "op") ?? "==";

                string left = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                    state.Trigger,
                    rawLeft,
                    LegacyBotSource.MixItUp,
                    state.PlatformId,
                    state.ItemKey,
                    tagConverter,
                    slashCommandAnalyzer,
                    planDiagnostics,
                    secrets,
                    emittedSecrets).ConvertedTemplate;
                string right = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                    state.Trigger,
                    rawRight,
                    LegacyBotSource.MixItUp,
                    state.PlatformId,
                    state.ItemKey,
                    tagConverter,
                    slashCommandAnalyzer,
                    planDiagnostics,
                    secrets,
                    emittedSecrets).ConvertedTemplate;

                clauses.Add(new ActionBlockConditionClause(left, ThirdPartyImporterSupport.MapComparisonOperator(rawOp), right));
            }
        }
        else
        {
            string rawLeft = ThirdPartyImporterSupport.GetString(action, "value1", "left") ?? string.Empty;
            string rawRight = ThirdPartyImporterSupport.GetString(action, "value2", "right") ?? string.Empty;
            string rawOp = ThirdPartyImporterSupport.GetString(action, "comparisonType", "operator", "op") ?? "==";
            if (!string.IsNullOrWhiteSpace(rawLeft))
            {
                clauses.Add(new ActionBlockConditionClause(rawLeft, ThirdPartyImporterSupport.MapComparisonOperator(rawOp), rawRight));
            }
        }

        List<ActionBlock> thenBlocks = [];
        if (ThirdPartyImporterSupport.TryGetAnyProperty(action, out JsonElement thenElem, "thenActions", "actions")
            && thenElem.ValueKind == JsonValueKind.Array)
        {
            this.MapActions(thenElem, state, thenBlocks, planDiagnostics, secrets, emittedSecrets);
        }

        List<ActionBlock> elseBlocks = [];
        if (ThirdPartyImporterSupport.TryGetProperty(action, "elseActions", out JsonElement elseElem)
            && elseElem.ValueKind == JsonValueKind.Array)
        {
            this.MapActions(elseElem, state, elseBlocks, planDiagnostics, secrets, emittedSecrets);
        }

        return new IfActionBlock(
            new ActionBlockConditionGroup(clauses.AsReadOnly()),
            thenBlocks.AsReadOnly(),
            elseBlocks.Count > 0 ? elseBlocks.AsReadOnly() : null);
    }

    /// <summary>
    /// Parses Mix It Up timers into <see cref="ImportedTimerPlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of timers.</param>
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
            if (string.IsNullOrWhiteSpace(rawMessage)
                && ThirdPartyImporterSupport.TryGetProperty(item, "actions", out JsonElement actionsElem)
                && actionsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement action in actionsElem.EnumerateArray())
                {
                    string type = ThirdPartyImporterSupport.GetString(action, "$type", "type") ?? string.Empty;
                    if (type.Contains("ChatAction", StringComparison.OrdinalIgnoreCase))
                    {
                        rawMessage = ThirdPartyImporterSupport.GetString(action, "chatMessage", "message", "text") ?? string.Empty;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(rawMessage))
            {
                continue;
            }

            string name = ThirdPartyImporterSupport.GetString(item, "name")
                ?? string.Create(CultureInfo.InvariantCulture, $"timer_{index}");
            string itemKey = $"timer:mixitup:{name.Trim()}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                $"timer_{index}",
                rawMessage,
                LegacyBotSource.MixItUp,
                platformId,
                itemKey,
                tagConverter,
                slashCommandAnalyzer,
                diagnostics,
                secrets,
                emittedSecrets);

            int? intervalMinutes = ThirdPartyImporterSupport.GetInt32(item, "intervalMinutes", "timeInterval");
            int intervalSeconds = intervalMinutes.HasValue
                ? Math.Max(10, intervalMinutes.Value * 60)
                : Math.Max(10, ThirdPartyImporterSupport.GetInt32(item, "intervalSeconds", "interval") ?? 600);
            int minMessages = Math.Max(0, ThirdPartyImporterSupport.GetInt32(item, "minimumMessages", "chatLines", "lines") ?? 0);
            bool enabled = ThirdPartyImporterSupport.GetBoolean(item, "isEnabled", "enabled") ?? true;

            timers.Add(new ImportedTimerPlan(
                ItemKey: itemKey,
                PoolName: string.IsNullOrWhiteSpace(name) ? "Mix It Up Timers" : name.Trim(),
                MessageTemplate: outcome.ConvertedTemplate,
                IntervalSeconds: intervalSeconds,
                MinChatLinesThreshold: minMessages,
                IsEnabled: enabled,
                OriginalTemplate: rawMessage));
            index++;
        }
    }

    /// <summary>
    /// Parses Mix It Up quote objects into <see cref="ImportedQuotePlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of quotes.</param>
    /// <param name="quotes">Destination quote plan list.</param>
    private static void ParseQuotes(JsonElement array, List<ImportedQuotePlan> quotes)
    {
        int index = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            ImportedQuotePlan? quote = ThirdPartyImporterSupport.ParseQuoteObject(item, index, "mixitup");
            if (quote is not null)
            {
                quotes.Add(quote);
            }

            index++;
        }
    }

    /// <summary>
    /// Parses Mix It Up viewer currency records into <see cref="ImportedViewerProfilePlan"/> entries.
    /// </summary>
    /// <param name="element">JSON array or dictionary of viewer records.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="viewers">Destination viewer plan list.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Viewer login handles are canonically lowercase.")]
    private static void ParseViewers(
        JsonElement element,
        string platformId,
        List<ImportedViewerProfilePlan> viewers)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? username = ThirdPartyImporterSupport.GetString(item, "username", "user", "login", "name");
                if (string.IsNullOrWhiteSpace(username))
                {
                    continue;
                }

                string display = ThirdPartyImporterSupport.GetString(item, "displayName") ?? username.Trim();
                string login = username.Trim().ToLowerInvariant();
                long? points = ThirdPartyImporterSupport.GetInt64(item, "amount", "points", "currency", "balance");
                long? watchTimeSeconds = ThirdPartyImporterSupport.GetInt64(item, "watchTimeSeconds");
                if (!watchTimeSeconds.HasValue)
                {
                    long? minutes = ThirdPartyImporterSupport.GetInt64(item, "viewingMinutes", "minutes", "watchtime");
                    if (minutes.HasValue)
                    {
                        watchTimeSeconds = Math.Max(0L, minutes.Value * 60L);
                    }
                }

                viewers.Add(new ImportedViewerProfilePlan(
                    ItemKey: $"viewer:{platformId}:{login}",
                    PlatformId: platformId,
                    PlatformUserId: ThirdPartyImporterSupport.GetString(item, "id", "userId") ?? login,
                    Login: login,
                    DisplayName: display,
                    Points: points,
                    WatchTimeSeconds: watchTimeSeconds));
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in element.EnumerateObject())
            {
                string display = prop.Name.Trim();
                string login = display.ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(login))
                {
                    continue;
                }

                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt64(out long points))
                {
                    viewers.Add(new ImportedViewerProfilePlan(
                        ItemKey: $"viewer:{platformId}:{login}",
                        PlatformId: platformId,
                        PlatformUserId: login,
                        Login: login,
                        DisplayName: display,
                        Points: Math.Max(0L, points)));
                }
            }
        }
    }

    /// <summary>
    /// Parses Mix It Up rank tiers into <see cref="ImportedRankTierPlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of rank tiers.</param>
    /// <param name="ranks">Destination rank plan list.</param>
    private static void ParseRanks(JsonElement array, List<ImportedRankTierPlan> ranks)
    {
        int index = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? title = ThirdPartyImporterSupport.GetString(item, "name", "title", "rank");
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            int? hours = ThirdPartyImporterSupport.GetInt32(item, "hours", "requiredHours");
            int minLevel = ThirdPartyImporterSupport.GetInt32(item, "minLevel", "minimumPoints", "points", "level") ?? hours ?? index;
            long? watchTimeSeconds = hours.HasValue ? Math.Max(0L, hours.Value * 3600L) : null;

            ranks.Add(new ImportedRankTierPlan(
                ItemKey: $"rank:mixitup:{minLevel}:{title.Trim()}",
                MinLevel: Math.Max(0, minLevel),
                Title: title.Trim(),
                RequiredWatchTimeSeconds: watchTimeSeconds));
            index++;
        }
    }

    /// <summary>
    /// Tracks accumulated blocks, first chat template, guards, and diagnostics while mapping a Mix It Up command's action list.
    /// </summary>
    /// <param name="trigger">Normalized command trigger.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="itemKey">Stable command item key.</param>
    private sealed class CommandActionState(string trigger, string platformId, string itemKey)
    {
        /// <summary>Gets the normalized command trigger.</summary>
        public string Trigger { get; } = trigger;

        /// <summary>Gets the normalized platform identifier.</summary>
        public string PlatformId { get; } = platformId;

        /// <summary>Gets the stable item key.</summary>
        public string ItemKey { get; } = itemKey;

        /// <summary>Gets the mapped root Action Block steps.</summary>
        public List<ActionBlock> Blocks { get; } = [];

        /// <summary>Gets the diagnostics accumulated for this command.</summary>
        public List<BotMigrationDiagnostic> CommandDiagnostics { get; } = [];

        /// <summary>Gets the first raw message template encountered.</summary>
        public string? FirstOriginalMessage { get; private set; }

        /// <summary>Gets the first converted message template encountered.</summary>
        public string? FirstConvertedMessage { get; private set; }

        /// <summary>Gets the delivery mode of the first chat action.</summary>
        public CommandDeliveryMode FirstDeliveryMode { get; private set; } = CommandDeliveryMode.Chat;

        /// <summary>Gets whether moderator edits should be locked.</summary>
        public bool LockModeratorEdits { get; private set; }

        /// <summary>Gets the extracted stream status requirement.</summary>
        public StreamStatusRequirement StreamStatusRequirement { get; private set; } = StreamStatusRequirement.Both;

        /// <summary>Gets whether any action requires Action Block upgrade.</summary>
        public bool RequiresActionBlockUpgrade { get; private set; }

        /// <summary>Gets or sets whether a privileged slash command was detected.</summary>
        public bool HasPrivilegedSlash { get; set; }

        /// <summary>Gets or sets the required permission key for privileged slash commands.</summary>
        public string? RequiredPermissionKey { get; set; }

        /// <summary>Gets or sets whether execution is restricted strictly to the broadcaster.</summary>
        public bool BroadcasterOnly { get; set; }

        /// <summary>
        /// Records templates, guards, and diagnostics from a converted chat action.
        /// </summary>
        /// <param name="outcome">Conversion outcome.</param>
        /// <param name="deliveryMode">Chat delivery mode.</param>
        public void RecordOutcome(TemplateConversionOutcome outcome, CommandDeliveryMode deliveryMode)
        {
            if (this.FirstOriginalMessage is null)
            {
                this.FirstOriginalMessage = outcome.OriginalTemplate;
                this.FirstConvertedMessage = outcome.ConvertedTemplate;
                this.FirstDeliveryMode = deliveryMode;
            }

            this.LockModeratorEdits |= outcome.TagResult.LockModeratorEdits;
            this.RequiresActionBlockUpgrade |= outcome.TagResult.RequiresActionBlockUpgrade;
            if (outcome.TagResult.StreamStatusRequirement != StreamStatusRequirement.Both)
            {
                this.StreamStatusRequirement = outcome.TagResult.StreamStatusRequirement;
            }

            this.CommandDiagnostics.AddRange(outcome.CommandDiagnostics);
        }
    }
}
