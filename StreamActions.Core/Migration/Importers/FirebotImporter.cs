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

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Migration.Importers;

/// <summary>
/// Imports Firebot V5 JSON exports and backups containing commands, effect trees, counters, timers, quotes, currency, viewers, and ranks.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
public sealed class FirebotImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer) : IBotMigrationImporter
{
    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.Firebot;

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
            if (ThirdPartyImporterSupport.TryGetProperty(root, "commands", out JsonElement commandsElem))
            {
                this.ParseCommandsSection(commandsElem, platformId, commands, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "customCommands", out JsonElement customCmdsElem))
            {
                this.ParseCommandsSection(customCmdsElem, platformId, commands, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "counters", out JsonElement countersElem))
            {
                ThirdPartyImporterSupport.ParseCountersElement(countersElem, "firebot", counters);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "timers", out JsonElement timersElem))
            {
                this.ParseTimersSection(timersElem, platformId, timers, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "quotes", out JsonElement quotesElem))
            {
                ParseQuotesSection(quotesElem, quotes);
            }

            if (ThirdPartyImporterSupport.TryGetAnyProperty(root, out JsonElement viewersElem, "viewers", "users", "currency"))
            {
                ParseViewersSection(viewersElem, platformId, viewers);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(root, "ranks", out JsonElement ranksElem))
            {
                ParseRanksSection(ranksElem, ranks);
            }
        }
        else
        {
            diagnostics.Add(new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.MalformedRow,
                "Firebot export root JSON value must be an object or array."));
        }

        return new BotMigrationPlan(
            Source: LegacyBotSource.Firebot,
            SourceLabel: "Firebot V5 (JSON)",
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
    /// Parses a Firebot commands section supporting arrays, <c>customCommands</c> wrapper objects, or ID-keyed maps.
    /// </summary>
    /// <param name="section">Commands JSON element.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseCommandsSection(
        JsonElement section,
        string platformId,
        List<ImportedCommandPlan> commands,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        if (section.ValueKind == JsonValueKind.Array)
        {
            this.ParseCommandsArray(section, platformId, commands, diagnostics, secrets, emittedSecrets);
            return;
        }

        if (section.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        bool foundNestedWrapper = false;
        if (ThirdPartyImporterSupport.TryGetProperty(section, "customCommands", out JsonElement nestedCustom))
        {
            foundNestedWrapper = true;
            this.ParseCommandsSection(nestedCustom, platformId, commands, diagnostics, secrets, emittedSecrets);
        }

        if (foundNestedWrapper)
        {
            return;
        }

        foreach (JsonProperty prop in section.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                this.AddCommand(prop.Value, prop.Name, platformId, commands, diagnostics, secrets, emittedSecrets);
            }
        }
    }

    /// <summary>
    /// Parses a JSON array of Firebot command objects.
    /// </summary>
    /// <param name="array">JSON array of command objects.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseCommandsArray(
        JsonElement array,
        string platformId,
        List<ImportedCommandPlan> commands,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        foreach (JsonElement cmd in array.EnumerateArray())
        {
            if (cmd.ValueKind == JsonValueKind.Object)
            {
                this.AddCommand(cmd, fallbackTrigger: null, platformId, commands, diagnostics, secrets, emittedSecrets);
            }
        }
    }

    /// <summary>
    /// Converts a single Firebot command object and its <c>effects.list</c> into an <see cref="ImportedCommandPlan"/>.
    /// </summary>
    /// <param name="cmd">JSON object representing the command.</param>
    /// <param name="fallbackTrigger">Optional dictionary key fallback for the trigger.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void AddCommand(
        JsonElement cmd,
        string? fallbackTrigger,
        string platformId,
        List<ImportedCommandPlan> commands,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        string trigger = ThirdPartyImporterSupport.NormalizeTrigger(
            ThirdPartyImporterSupport.GetString(cmd, "trigger", "command", "name") ?? fallbackTrigger);
        if (string.IsNullOrWhiteSpace(trigger))
        {
            return;
        }

        string itemKey = $"command:{trigger}";
        List<BotMigrationDiagnostic> cmdDiagnostics = [];
        EffectMappingState state = new(trigger, platformId, itemKey, cmdDiagnostics);

        if (ThirdPartyImporterSupport.TryGetProperty(cmd, "effects", out JsonElement effectsObj))
        {
            JsonElement effectsList = effectsObj.ValueKind == JsonValueKind.Array
                ? effectsObj
                : ThirdPartyImporterSupport.TryGetProperty(effectsObj, "list", out JsonElement nestedList) && nestedList.ValueKind == JsonValueKind.Array
                    ? nestedList
                    : default;

            if (effectsList.ValueKind == JsonValueKind.Array)
            {
                this.MapEffectsList(effectsList, state, state.Blocks, diagnostics, secrets, emittedSecrets);
            }
        }
        else
        {
            string? rawInline = ThirdPartyImporterSupport.GetString(cmd, "response", "message", "text");
            if (!string.IsNullOrWhiteSpace(rawInline))
            {
                this.MapChatMessage(rawInline, isWhisper: false, state, state.Blocks, diagnostics, secrets, emittedSecrets);
            }
        }

        bool isSimpleSingleChat = state.Blocks.Count == 1
            && state.Blocks[0] is SendMessageActionBlock
            && !state.HasPrivilegedSlash
            && !state.RequiresActionBlockUpgrade;

        string responseTemplate = state.FirstConvertedMessage ?? string.Empty;
        string originalTemplate = state.FirstOriginalMessage ?? responseTemplate;
        PlatformUserDesignations designations = ParsePermissions(cmd);
        if (state.BroadcasterOnly)
        {
            designations = PlatformUserDesignations.Broadcaster;
        }

        (int globalCooldown, int userCooldown) = ParseCooldowns(cmd);
        long cost = Math.Max(0L, ThirdPartyImporterSupport.GetInt64(cmd, "cost", "currencyCost") ?? 0L);
        bool enabled = ThirdPartyImporterSupport.GetBoolean(cmd, "active", "enabled", "isEnabled") ?? true;
        IReadOnlyList<string> aliases = ThirdPartyImporterSupport.NormalizeAliases(
            ThirdPartyImporterSupport.GetStringList(cmd, "aliases", "alias"),
            trigger);
        bool promote = !isSimpleSingleChat && state.Blocks.Count > 0;

        commands.Add(new ImportedCommandPlan(
            ItemKey: itemKey,
            Trigger: trigger,
            ResponseTemplate: responseTemplate,
            Aliases: aliases,
            GlobalCooldownSeconds: globalCooldown,
            UserCooldownSeconds: userCooldown,
            CostPoints: cost,
            RequiredDesignations: designations,
            IsEnabled: enabled,
            LockModeratorEdits: state.LockModeratorEdits,
            StreamStatusRequirement: state.StreamStatusRequirement,
            AllowedUsers: state.AllowedUsers.Count > 0 ? state.AllowedUsers.AsReadOnly() : null,
            AllowedGames: state.AllowedGames.Count > 0 ? state.AllowedGames.AsReadOnly() : null,
            MinRequiredArgs: state.MinRequiredArgs,
            DeliveryMode: state.FirstDeliveryMode,
            PromoteToActionBlock: promote,
            RequiredActionPermissionKey: state.RequiredPermissionKey,
            BroadcasterOnly: state.BroadcasterOnly,
            PromotedActionBlocks: promote ? state.Blocks.AsReadOnly() : null,
            Diagnostics: cmdDiagnostics.Count > 0 ? cmdDiagnostics.AsReadOnly() : null,
            OriginalTemplate: originalTemplate));
    }

    /// <summary>
    /// Recursively maps a Firebot <c>effects.list</c> array into StreamActions <see cref="ActionBlock"/> steps.
    /// </summary>
    /// <param name="effectsList">JSON array of Firebot effects.</param>
    /// <param name="state">Per-command accumulator state.</param>
    /// <param name="target">Target list receiving mapped Action Blocks.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void MapEffectsList(
        JsonElement effectsList,
        EffectMappingState state,
        List<ActionBlock> target,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        foreach (JsonElement effect in effectsList.EnumerateArray())
        {
            if (effect.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string effectType = (ThirdPartyImporterSupport.GetString(effect, "type") ?? string.Empty).Trim().ToUpperInvariant();
            switch (effectType)
            {
                case "FIREBOT:CHAT":
                    {
                        string rawMessage = ThirdPartyImporterSupport.GetString(effect, "message", "text") ?? string.Empty;
                        bool whisper = ThirdPartyImporterSupport.GetBoolean(effect, "whisper") ?? false;
                        this.MapChatMessage(rawMessage, whisper, state, target, planDiagnostics, secrets, emittedSecrets);
                        break;
                    }

                case "FIREBOT:DELAY":
                    {
                        int durationMs = ThirdPartyImporterSupport.ParseDelayMilliseconds(
                            effect,
                            ["durationMs", "delayMs"],
                            ["delay", "seconds"],
                            defaultMs: 1000);
                        target.Add(new DelayActionBlock(durationMs));
                        break;
                    }

                case "FIREBOT:CONDITIONAL-EFFECTS":
                    {
                        IfActionBlock ifBlock = this.MapConditionalEffect(effect, state, planDiagnostics, secrets, emittedSecrets);
                        target.Add(ifBlock);
                        break;
                    }

                case "FIREBOT:HTTP-REQUEST":
                    {
                        string rawUrl = ThirdPartyImporterSupport.GetString(effect, "url") ?? string.Empty;
                        TemplateConversionOutcome urlOutcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                            state.Trigger,
                            rawUrl,
                            LegacyBotSource.Firebot,
                            state.PlatformId,
                            state.ItemKey,
                            tagConverter,
                            slashCommandAnalyzer,
                            planDiagnostics,
                            secrets,
                            emittedSecrets);
                        state.RecordDiagnostics(urlOutcome.CommandDiagnostics);

                        string method = (ThirdPartyImporterSupport.GetString(effect, "method") ?? "GET").Trim().ToUpperInvariant();
                        Dictionary<string, string> parameters = new(StringComparer.Ordinal)
                        {
                            ["url"] = urlOutcome.ConvertedTemplate,
                            ["method"] = method,
                        };

                        string? body = ThirdPartyImporterSupport.GetString(effect, "body");
                        if (!string.IsNullOrEmpty(body))
                        {
                            TemplateConversionOutcome bodyOutcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                                state.Trigger,
                                body,
                                LegacyBotSource.Firebot,
                                state.PlatformId,
                                state.ItemKey,
                                tagConverter,
                                slashCommandAnalyzer,
                                planDiagnostics,
                                secrets,
                                emittedSecrets);
                            state.RecordDiagnostics(bodyOutcome.CommandDiagnostics);
                            parameters["body"] = bodyOutcome.ConvertedTemplate;
                        }

                        string? contentType = ThirdPartyImporterSupport.GetString(effect, "contentType");
                        if (!string.IsNullOrWhiteSpace(contentType))
                        {
                            parameters["contentType"] = contentType.Trim();
                        }

                        target.Add(new PlatformActionBlock("core.http.request", parameters));
                        break;
                    }

                case "FIREBOT:PLAY-SOUND":
                    {
                        string? mediaFile = ThirdPartyImporterSupport.GetString(effect, "filepath", "soundPath", "file", "mediaFile", "media_file");
                        string? message = ThirdPartyImporterSupport.GetString(effect, "message", "name");
                        Dictionary<string, string> parameters = new(StringComparer.Ordinal);
                        if (!string.IsNullOrWhiteSpace(mediaFile))
                        {
                            parameters["media_file"] = mediaFile.Trim();
                        }

                        parameters["message"] = string.IsNullOrWhiteSpace(message)
                            ? mediaFile?.Trim() ?? "Sound alert"
                            : message.Trim();

                        double? durationSeconds = ThirdPartyImporterSupport.GetDouble(effect, "durationSeconds", "duration_seconds", "duration");
                        if (durationSeconds.HasValue)
                        {
                            parameters["duration_seconds"] = durationSeconds.Value.ToString(CultureInfo.InvariantCulture);
                        }

                        double? volume = ThirdPartyImporterSupport.GetDouble(effect, "volume");
                        if (volume.HasValue)
                        {
                            parameters["volume"] = volume.Value.ToString(CultureInfo.InvariantCulture);
                        }

                        target.Add(new PlatformActionBlock("overlay.trigger_custom_alert", parameters));
                        break;
                    }

                case "OBS:CHANGE-SCENE":
                case "EBIGGZ:OBS-CHANGE-SCENE":
                    {
                        string sceneName = ThirdPartyImporterSupport.GetString(effect, "sceneName", "scene", "name") ?? string.Empty;
                        target.Add(new PlatformActionBlock(
                            "obs.switch_scene",
                            new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["sceneName"] = sceneName,
                            }));
                        break;
                    }

                case "FIREBOT:UPDATE-COUNTER":
                    {
                        string counterName = ThirdPartyImporterSupport.GetString(effect, "counterId", "counterName", "name", "counter") ?? string.Empty;
                        long delta = ThirdPartyImporterSupport.GetInt64(effect, "value", "delta", "amount") ?? 1L;
                        Dictionary<string, string> parameters = new(StringComparer.Ordinal)
                        {
                            ["name"] = counterName,
                            ["delta"] = delta.ToString(CultureInfo.InvariantCulture),
                        };

                        string? gameCategory = ThirdPartyImporterSupport.GetString(effect, "gameCategory", "game");
                        if (!string.IsNullOrWhiteSpace(gameCategory))
                        {
                            parameters["gameCategory"] = gameCategory.Trim();
                        }

                        target.Add(new PlatformActionBlock("core.counter.increment", parameters));
                        break;
                    }

                default:
                    {
                        BotMigrationDiagnostic diag = new(
                            MigrationDiagnosticSeverity.Warning,
                            BotMigrationDiagnosticCode.UnsupportedItem,
                            $"Unsupported Firebot effect type '{ThirdPartyImporterSupport.GetString(effect, "type") ?? "unknown"}' skipped.",
                            SourceKey: state.ItemKey);
                        state.CommandDiagnostics.Add(diag);
                        planDiagnostics.Add(diag);
                        break;
                    }
            }
        }
    }

    /// <summary>
    /// Converts a Firebot chat message effect into either a <see cref="SendMessageActionBlock"/> or promoted privileged slash command blocks.
    /// </summary>
    /// <param name="rawMessage">Raw message template.</param>
    /// <param name="isWhisper">Whether the chat effect sends a whisper.</param>
    /// <param name="state">Per-command accumulator state.</param>
    /// <param name="target">Destination Action Block list.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void MapChatMessage(
        string rawMessage,
        bool isWhisper,
        EffectMappingState state,
        List<ActionBlock> target,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            state.Trigger,
            rawMessage,
            LegacyBotSource.Firebot,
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
    /// Maps a Firebot <c>firebot:conditional-effects</c> block into an <see cref="IfActionBlock"/>.
    /// </summary>
    /// <param name="effect">JSON object representing the conditional effect.</param>
    /// <param name="state">Per-command accumulator state.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    /// <returns>The constructed <see cref="IfActionBlock"/>.</returns>
    private IfActionBlock MapConditionalEffect(
        JsonElement effect,
        EffectMappingState state,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        List<ActionBlockConditionClause> clauses = [];
        JsonElement condSource = default;

        if (ThirdPartyImporterSupport.TryGetProperty(effect, "if", out JsonElement ifObj) && ifObj.ValueKind == JsonValueKind.Object)
        {
            _ = ThirdPartyImporterSupport.TryGetProperty(ifObj, "conditions", out condSource);
        }
        else if (ThirdPartyImporterSupport.TryGetProperty(effect, "conditions", out JsonElement directConds))
        {
            condSource = directConds;
        }

        if (condSource.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement cond in condSource.EnumerateArray())
            {
                if (cond.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string rawLeft = ThirdPartyImporterSupport.GetString(cond, "leftSideValue", "left", "variable") ?? string.Empty;
                string rawRight = ThirdPartyImporterSupport.GetString(cond, "rightSideValue", "right", "value") ?? string.Empty;
                string rawOp = ThirdPartyImporterSupport.GetString(cond, "comparisonType", "operator", "op") ?? "==";
                string? rawCombinator = ThirdPartyImporterSupport.GetString(cond, "combinator", "logic");
                ActionBlockLogicalCombinator combinator = string.Equals(rawCombinator, "or", StringComparison.OrdinalIgnoreCase)
                    ? ActionBlockLogicalCombinator.Or
                    : ActionBlockLogicalCombinator.And;

                string left = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                    state.Trigger,
                    rawLeft,
                    LegacyBotSource.Firebot,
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
                    LegacyBotSource.Firebot,
                    state.PlatformId,
                    state.ItemKey,
                    tagConverter,
                    slashCommandAnalyzer,
                    planDiagnostics,
                    secrets,
                    emittedSecrets).ConvertedTemplate;

                clauses.Add(new ActionBlockConditionClause(
                    left,
                    ThirdPartyImporterSupport.MapComparisonOperator(rawOp),
                    right,
                    combinator));
            }
        }

        List<ActionBlock> thenBlocks = [];
        if (ThirdPartyImporterSupport.TryGetAnyProperty(effect, out JsonElement thenContainer, "thenEffects", "effects"))
        {
            JsonElement thenArray = thenContainer.ValueKind == JsonValueKind.Array
                ? thenContainer
                : ThirdPartyImporterSupport.TryGetProperty(thenContainer, "list", out JsonElement list) && list.ValueKind == JsonValueKind.Array
                    ? list
                    : default;
            if (thenArray.ValueKind == JsonValueKind.Array)
            {
                this.MapEffectsList(thenArray, state, thenBlocks, planDiagnostics, secrets, emittedSecrets);
            }
        }

        List<ActionBlock> elseBlocks = [];
        if (ThirdPartyImporterSupport.TryGetProperty(effect, "elseEffects", out JsonElement elseContainer))
        {
            JsonElement elseArray = elseContainer.ValueKind == JsonValueKind.Array
                ? elseContainer
                : ThirdPartyImporterSupport.TryGetProperty(elseContainer, "list", out JsonElement list) && list.ValueKind == JsonValueKind.Array
                    ? list
                    : default;
            if (elseArray.ValueKind == JsonValueKind.Array)
            {
                this.MapEffectsList(elseArray, state, elseBlocks, planDiagnostics, secrets, emittedSecrets);
            }
        }

        return new IfActionBlock(
            new ActionBlockConditionGroup(clauses.AsReadOnly()),
            thenBlocks.AsReadOnly(),
            elseBlocks.Count > 0 ? elseBlocks.AsReadOnly() : null);
    }

    /// <summary>
    /// Parses Firebot timers from either a JSON array or an ID-keyed object dictionary.
    /// </summary>
    /// <param name="section">Timers JSON element.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="timers">Destination timer plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseTimersSection(
        JsonElement section,
        string platformId,
        List<ImportedTimerPlan> timers,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        int index = 0;
        if (section.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in section.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    this.AddTimer(item, index, platformId, timers, diagnostics, secrets, emittedSecrets);
                    index++;
                }
            }
        }
        else if (section.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in section.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    this.AddTimer(prop.Value, index, platformId, timers, diagnostics, secrets, emittedSecrets);
                    index++;
                }
            }
        }
    }

    /// <summary>
    /// Converts a single Firebot timer object into an <see cref="ImportedTimerPlan"/>.
    /// </summary>
    /// <param name="item">Timer JSON object.</param>
    /// <param name="index">Zero-based index used for fallback item keys.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="timers">Destination timer plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void AddTimer(
        JsonElement item,
        int index,
        string platformId,
        List<ImportedTimerPlan> timers,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        string rawMessage = ThirdPartyImporterSupport.GetString(item, "message", "response", "text") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawMessage)
            && ThirdPartyImporterSupport.TryGetProperty(item, "effects", out JsonElement effectsObj))
        {
            JsonElement list = effectsObj.ValueKind == JsonValueKind.Array
                ? effectsObj
                : ThirdPartyImporterSupport.TryGetProperty(effectsObj, "list", out JsonElement nested) && nested.ValueKind == JsonValueKind.Array
                    ? nested
                    : default;
            if (list.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement effect in list.EnumerateArray())
                {
                    if (string.Equals(ThirdPartyImporterSupport.GetString(effect, "type"), "firebot:chat", StringComparison.OrdinalIgnoreCase))
                    {
                        rawMessage = ThirdPartyImporterSupport.GetString(effect, "message", "text") ?? string.Empty;
                        break;
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return;
        }

        string name = ThirdPartyImporterSupport.GetString(item, "name")
            ?? string.Create(CultureInfo.InvariantCulture, $"timer_{index}");
        string itemKey = $"timer:firebot:{name.Trim()}";
        TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            $"timer_{index}",
            rawMessage,
            LegacyBotSource.Firebot,
            platformId,
            itemKey,
            tagConverter,
            slashCommandAnalyzer,
            diagnostics,
            secrets,
            emittedSecrets);

        int? intervalMinutes = ThirdPartyImporterSupport.GetInt32(item, "intervalMinutes");
        int intervalSeconds = intervalMinutes.HasValue
            ? Math.Max(10, intervalMinutes.Value * 60)
            : Math.Max(10, ThirdPartyImporterSupport.GetInt32(item, "intervalSeconds", "interval") ?? 600);
        int chatLines = Math.Max(0, ThirdPartyImporterSupport.GetInt32(item, "requiredChatLines", "chatLines", "lines") ?? 0);
        bool enabled = ThirdPartyImporterSupport.GetBoolean(item, "active", "enabled", "isEnabled") ?? true;

        timers.Add(new ImportedTimerPlan(
            ItemKey: itemKey,
            PoolName: string.IsNullOrWhiteSpace(name) ? "Firebot Timers" : name.Trim(),
            MessageTemplate: outcome.ConvertedTemplate,
            IntervalSeconds: intervalSeconds,
            MinChatLinesThreshold: chatLines,
            IsEnabled: enabled,
            OriginalTemplate: rawMessage));
    }

    /// <summary>
    /// Parses Firebot quotes from a JSON array or ID-keyed object dictionary.
    /// </summary>
    /// <param name="section">Quotes JSON element.</param>
    /// <param name="quotes">Destination quote plan list.</param>
    private static void ParseQuotesSection(JsonElement section, List<ImportedQuotePlan> quotes)
    {
        int index = 0;
        if (section.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in section.EnumerateArray())
            {
                ImportedQuotePlan? quote = ThirdPartyImporterSupport.ParseQuoteObject(item, index, "firebot");
                if (quote is not null)
                {
                    quotes.Add(quote);
                }

                index++;
            }
        }
        else if (section.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in section.EnumerateObject())
            {
                ImportedQuotePlan? quote = ThirdPartyImporterSupport.ParseQuoteObject(prop.Value, index, "firebot");
                if (quote is not null)
                {
                    quotes.Add(quote);
                }

                index++;
            }
        }
    }

    /// <summary>
    /// Parses Firebot viewers or currency records into <see cref="ImportedViewerProfilePlan"/> entries.
    /// </summary>
    /// <param name="section">JSON array or dictionary of viewer records.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="viewers">Destination viewer plan list.</param>
    private static void ParseViewersSection(
        JsonElement section,
        string platformId,
        List<ImportedViewerProfilePlan> viewers)
    {
        if (section.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in section.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    AddViewer(item, fallbackName: null, platformId, viewers);
                }
            }
        }
        else if (section.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in section.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    AddViewer(prop.Value, prop.Name, platformId, viewers);
                }
            }
        }
    }

    /// <summary>
    /// Adds a single Firebot viewer profile to <paramref name="viewers"/>.
    /// </summary>
    /// <param name="item">Viewer JSON object.</param>
    /// <param name="fallbackName">Optional dictionary key fallback for the username.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="viewers">Destination viewer plan list.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Viewer login handles are canonically lowercase.")]
    private static void AddViewer(
        JsonElement item,
        string? fallbackName,
        string platformId,
        List<ImportedViewerProfilePlan> viewers)
    {
        string? username = ThirdPartyImporterSupport.GetString(item, "username", "user", "login", "name") ?? fallbackName;
        if (string.IsNullOrWhiteSpace(username))
        {
            return;
        }

        string display = ThirdPartyImporterSupport.GetString(item, "displayName") ?? username.Trim();
        string login = username.Trim().ToLowerInvariant();
        long? points = ThirdPartyImporterSupport.GetInt64(item, "points", "balance", "amount", "currency");
        if (!points.HasValue && ThirdPartyImporterSupport.TryGetProperty(item, "currency", out JsonElement currObj) && currObj.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in currObj.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt64(out long amount))
                {
                    points = amount;
                    break;
                }
            }
        }

        long? watchTimeSeconds = ThirdPartyImporterSupport.GetInt64(item, "watchTimeSeconds");
        if (!watchTimeSeconds.HasValue)
        {
            long? minutes = ThirdPartyImporterSupport.GetInt64(item, "minutesInChannel", "minutes", "watchtime");
            if (minutes.HasValue)
            {
                watchTimeSeconds = Math.Max(0L, minutes.Value * 60L);
            }
        }

        viewers.Add(new ImportedViewerProfilePlan(
            ItemKey: $"viewer:{platformId}:{login}",
            PlatformId: platformId,
            PlatformUserId: ThirdPartyImporterSupport.GetString(item, "_id", "id") ?? login,
            Login: login,
            DisplayName: display,
            Points: points,
            WatchTimeSeconds: watchTimeSeconds));
    }

    /// <summary>
    /// Parses Firebot rank tiers from a JSON array or dictionary.
    /// </summary>
    /// <param name="section">Ranks JSON element.</param>
    /// <param name="ranks">Destination rank plan list.</param>
    private static void ParseRanksSection(JsonElement section, List<ImportedRankTierPlan> ranks)
    {
        int index = 0;
        if (section.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in section.EnumerateArray())
            {
                AddRank(item, index, ranks);
                index++;
            }
        }
        else if (section.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in section.EnumerateObject())
            {
                AddRank(prop.Value, index, ranks);
                index++;
            }
        }
    }

    /// <summary>
    /// Adds a single Firebot rank tier entry when valid.
    /// </summary>
    /// <param name="item">JSON object describing the rank tier.</param>
    /// <param name="index">Zero-based index fallback for <see cref="ImportedRankTierPlan.MinLevel"/>.</param>
    /// <param name="ranks">Destination rank plan list.</param>
    private static void AddRank(JsonElement item, int index, List<ImportedRankTierPlan> ranks)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? title = ThirdPartyImporterSupport.GetString(item, "name", "title", "rank");
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        int? hours = ThirdPartyImporterSupport.GetInt32(item, "hours", "requiredHours");
        int minLevel = ThirdPartyImporterSupport.GetInt32(item, "minLevel", "level", "points") ?? hours ?? index;
        long? watchTimeSeconds = hours.HasValue ? Math.Max(0L, hours.Value * 3600L) : null;

        ranks.Add(new ImportedRankTierPlan(
            ItemKey: $"rank:firebot:{minLevel}:{title.Trim()}",
            MinLevel: Math.Max(0, minLevel),
            Title: title.Trim(),
            RequiredWatchTimeSeconds: watchTimeSeconds));
    }

    /// <summary>
    /// Maps Firebot permission metadata or <c>restrictionData.restrictions</c> to <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <returns>Mapped <see cref="PlatformUserDesignations"/> flags.</returns>
    private static PlatformUserDesignations ParsePermissions(JsonElement cmd)
    {
        if (ThirdPartyImporterSupport.TryGetProperty(cmd, "restrictionData", out JsonElement restData)
            && ThirdPartyImporterSupport.TryGetProperty(restData, "restrictions", out JsonElement restArray)
            && restArray.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement restriction in restArray.EnumerateArray())
            {
                if (!string.Equals(ThirdPartyImporterSupport.GetString(restriction, "type"), "firebot:permissions", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                List<string> roleIds = ThirdPartyImporterSupport.GetStringList(restriction, "roleIds", "roles");
                if (roleIds.Count == 0)
                {
                    continue;
                }

                PlatformUserDesignations combined = PlatformUserDesignations.None;
                foreach (string role in roleIds)
                {
                    combined |= ThirdPartyImporterSupport.MapPermissionString(role);
                }

                if (combined != PlatformUserDesignations.None)
                {
                    return combined;
                }
            }
        }

        return ThirdPartyImporterSupport.MapPermissionString(
            ThirdPartyImporterSupport.GetString(cmd, "permission", "role", "userLevel"));
    }

    /// <summary>
    /// Extracts global and per-user cooldown durations in seconds from a Firebot command object.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <returns>Tuple of global and per-user cooldowns in seconds.</returns>
    private static (int GlobalSeconds, int UserSeconds) ParseCooldowns(JsonElement cmd)
    {
        if (ThirdPartyImporterSupport.TryGetProperty(cmd, "cooldown", out JsonElement cdObj) && cdObj.ValueKind == JsonValueKind.Object)
        {
            int global = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cdObj, "global") ?? 0);
            int user = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cdObj, "user") ?? 0);
            return (global, user);
        }

        int flatGlobal = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldown", "cooldown") ?? 0);
        int flatUser = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "userCooldown") ?? 0);
        return (flatGlobal, flatUser);
    }

    /// <summary>
    /// Tracks accumulated blocks, first chat template, extracted guards, and diagnostics while mapping a command's Firebot effect tree.
    /// </summary>
    /// <param name="trigger">Normalized command trigger.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="itemKey">Stable command item key.</param>
    /// <param name="commandDiagnostics">Per-command diagnostics accumulator.</param>
    private sealed class EffectMappingState(
        string trigger,
        string platformId,
        string itemKey,
        List<BotMigrationDiagnostic> commandDiagnostics)
    {
        /// <summary>Gets the normalized command trigger.</summary>
        public string Trigger { get; } = trigger;

        /// <summary>Gets the normalized platform identifier.</summary>
        public string PlatformId { get; } = platformId;

        /// <summary>Gets the stable command item key.</summary>
        public string ItemKey { get; } = itemKey;

        /// <summary>Gets the per-command diagnostics list.</summary>
        public List<BotMigrationDiagnostic> CommandDiagnostics { get; } = commandDiagnostics;

        /// <summary>Gets the mapped root Action Block steps.</summary>
        public List<ActionBlock> Blocks { get; } = [];

        /// <summary>Gets extracted allowed users.</summary>
        public List<string> AllowedUsers { get; } = [];

        /// <summary>Gets extracted allowed games.</summary>
        public List<string> AllowedGames { get; } = [];

        /// <summary>Gets or sets the first raw message template encountered for diff previews.</summary>
        public string? FirstOriginalMessage { get; private set; }

        /// <summary>Gets or sets the first converted message template encountered.</summary>
        public string? FirstConvertedMessage { get; private set; }

        /// <summary>Gets or sets the delivery mode of the first chat message effect.</summary>
        public CommandDeliveryMode FirstDeliveryMode { get; private set; } = CommandDeliveryMode.Chat;

        /// <summary>Gets or sets whether moderator edits should be locked.</summary>
        public bool LockModeratorEdits { get; private set; }

        /// <summary>Gets or sets the extracted stream status requirement.</summary>
        public StreamStatusRequirement StreamStatusRequirement { get; private set; } = StreamStatusRequirement.Both;

        /// <summary>Gets or sets the minimum required argument count.</summary>
        public int? MinRequiredArgs { get; private set; }

        /// <summary>Gets or sets whether any effect requires Action Block upgrade.</summary>
        public bool RequiresActionBlockUpgrade { get; private set; }

        /// <summary>Gets or sets whether any chat effect contained a privileged slash command.</summary>
        public bool HasPrivilegedSlash { get; set; }

        /// <summary>Gets or sets the required permission key for privileged slash commands.</summary>
        public string? RequiredPermissionKey { get; set; }

        /// <summary>Gets or sets whether the command must be restricted to the broadcaster.</summary>
        public bool BroadcasterOnly { get; set; }

        /// <summary>
        /// Records diagnostics produced by a nested template conversion.
        /// </summary>
        /// <param name="diagnostics">Diagnostics to append.</param>
        public void RecordDiagnostics(IReadOnlyList<BotMigrationDiagnostic> diagnostics) =>
            this.CommandDiagnostics.AddRange(diagnostics);

        /// <summary>
        /// Records metadata, diagnostics, and first chat templates from a converted chat effect.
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

            if (outcome.TagResult.MinRequiredArgs.HasValue)
            {
                this.MinRequiredArgs = this.MinRequiredArgs.HasValue
                    ? Math.Max(this.MinRequiredArgs.Value, outcome.TagResult.MinRequiredArgs.Value)
                    : outcome.TagResult.MinRequiredArgs.Value;
            }

            this.AllowedUsers.AddRange(outcome.TagResult.AllowedUsers);
            this.AllowedGames.AddRange(outcome.TagResult.AllowedGames);
            this.RecordDiagnostics(outcome.CommandDiagnostics);
        }
    }
}
