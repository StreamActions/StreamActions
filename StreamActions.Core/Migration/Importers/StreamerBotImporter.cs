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

using StreamActions.Core.Actions;
using StreamActions.Core.Migration.Readers;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace StreamActions.Core.Migration.Importers;

/// <summary>
/// Imports Streamer.bot exports from either gzipped Base64 <c>SBAE...</c> export strings (with bounded decompression)
/// or uncompressed JSON files, mapping actions, sub-actions, commands, and timers while flagging Execute C# Code sub-actions for review.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
public sealed class StreamerBotImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer) : IBotMigrationImporter
{
    /// <summary>
    /// Magic prefix identifying Base64-encoded GZip Streamer.bot export strings.
    /// </summary>
    private const string _exportMagicPrefix = "SBAE";

    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.StreamerBot;

    /// <inheritdoc/>
    public async ValueTask<BotMigrationPlan> PreviewAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string platformId = ThirdPartyImporterSupport.NormalizePlatformId(request.DefaultPlatformId);
        (string jsonText, bool wasSbae) = await DecodePayloadAsync(request, cancellationToken).ConfigureAwait(false);
        using JsonDocument doc = ThirdPartyImporterSupport.ParseJsonDocumentFromText(jsonText);

        List<ImportedCommandPlan> commands = [];
        List<ImportedTimerPlan> timers = [];
        List<ImportedSecretPlan> secrets = [];
        List<ImportedActionBlockPlan> actionBlocks = [];
        List<BotMigrationDiagnostic> diagnostics = [];
        HashSet<string> emittedSecrets = new(StringComparer.OrdinalIgnoreCase);

        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Add(new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.MalformedRow,
                "Streamer.bot export root JSON value must be an object."));
        }
        else
        {
            JsonElement container = ThirdPartyImporterSupport.TryGetProperty(root, "data", out JsonElement dataObj) && dataObj.ValueKind == JsonValueKind.Object
                ? dataObj
                : root;

            Dictionary<string, MappedAction> actionsById = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> primaryTriggerByActionId = new(StringComparer.OrdinalIgnoreCase);
            List<JsonElement> rawCommands = [];

            if (ThirdPartyImporterSupport.TryGetProperty(container, "commands", out JsonElement cmdsElem) && cmdsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement cmd in cmdsElem.EnumerateArray())
                {
                    if (cmd.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    rawCommands.Add(cmd);
                    string? actionId = ThirdPartyImporterSupport.GetString(cmd, "actionId");
                    string trigger = ThirdPartyImporterSupport.NormalizeTrigger(
                        ThirdPartyImporterSupport.GetString(cmd, "command", "commands", "trigger", "name"));
                    if (!string.IsNullOrWhiteSpace(actionId) && !string.IsNullOrWhiteSpace(trigger))
                    {
                        _ = primaryTriggerByActionId.TryAdd(actionId.Trim(), trigger);
                    }
                }
            }

            if (ThirdPartyImporterSupport.TryGetProperty(container, "actions", out JsonElement actionsElem) && actionsElem.ValueKind == JsonValueKind.Array)
            {
                int actionIndex = 0;
                foreach (JsonElement actionElem in actionsElem.EnumerateArray())
                {
                    if (actionElem.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    MappedAction mapped = this.MapAction(
                        actionElem,
                        actionIndex,
                        platformId,
                        primaryTriggerByActionId,
                        diagnostics,
                        secrets,
                        emittedSecrets);
                    actionBlocks.Add(mapped.Plan);
                    if (!string.IsNullOrWhiteSpace(mapped.Id))
                    {
                        actionsById[mapped.Id] = mapped;
                    }

                    actionIndex++;
                }
            }

            foreach (JsonElement cmd in rawCommands)
            {
                this.MapCommand(cmd, platformId, actionsById, commands, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(container, "timers", out JsonElement timersElem) && timersElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseTimers(timersElem, platformId, timers, diagnostics, secrets, emittedSecrets);
            }
        }

        string sourceLabel = wasSbae ? "Streamer.bot (SBAE Export String)" : "Streamer.bot (JSON)";
        return new BotMigrationPlan(
            Source: LegacyBotSource.StreamerBot,
            SourceLabel: sourceLabel,
            Commands: commands.AsReadOnly(),
            Timers: timers.AsReadOnly(),
            Counters: [],
            Quotes: [],
            Secrets: secrets.AsReadOnly(),
            Viewers: [],
            Ranks: [],
            KeyValues: [],
            ActionBlocks: actionBlocks.AsReadOnly(),
            Diagnostics: diagnostics.AsReadOnly(),
            SkippedTables: []);
    }

    /// <summary>
    /// Reads and optionally Base64/GZip-decodes a Streamer.bot payload while enforcing <see cref="BotMigrationRequest.MaxDecompressedBytes"/>.
    /// </summary>
    /// <param name="request">The migration request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Tuple of decoded JSON text and whether an <c>SBAE</c> export prefix was decoded.</returns>
    /// <exception cref="InvalidDataException">Thrown when decompression exceeds <see cref="BotMigrationRequest.MaxDecompressedBytes"/> or when Base64/GZip data is invalid.</exception>
    private static async ValueTask<(string JsonText, bool WasSbae)> DecodePayloadAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken)
    {
        long maxBytes = request.MaxDecompressedBytes > 0
            ? request.MaxDecompressedBytes
            : BotMigrationRequest.DefaultMaxDecompressedBytes;

        string rawText = await ThirdPartyImporterSupport.ReadRawTextAsync(request, cancellationToken).ConfigureAwait(false);
        string trimmed = rawText.Trim();

        if (!trimmed.StartsWith(_exportMagicPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed, false);
        }

        string base64Payload = trimmed[_exportMagicPrefix.Length..].Trim();
        byte[] compressedBytes;
        try
        {
            compressedBytes = Convert.FromBase64String(base64Payload);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Streamer.bot SBAE export string contains invalid Base64 data.", ex);
        }

        using MemoryStream compressedStream = new(compressedBytes, writable: false);
        GZipStream gzipStream = new(compressedStream, CompressionMode.Decompress, leaveOpen: true);
        await using (gzipStream.ConfigureAwait(false))
        {
            BoundedDecompressionStream bounded = new(gzipStream, maxBytes, leaveOpen: true);
            await using (bounded.ConfigureAwait(false))
            {
                using StreamReader reader = new(bounded, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
                string decompressed = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                return (decompressed, true);
            }
        }
    }

    /// <summary>
    /// Maps a Streamer.bot action object and its sub-actions into an <see cref="ImportedActionBlockPlan"/> and intermediate lookup state.
    /// </summary>
    /// <param name="actionElem">JSON object describing the action.</param>
    /// <param name="actionIndex">Zero-based index fallback for naming.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="primaryTriggerByActionId">Mapping from action ID to primary linked command trigger.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    /// <returns>The mapped action wrapper.</returns>
    private MappedAction MapAction(
        JsonElement actionElem,
        int actionIndex,
        string platformId,
        Dictionary<string, string> primaryTriggerByActionId,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        string? id = ThirdPartyImporterSupport.GetString(actionElem, "id");
        string name = ThirdPartyImporterSupport.GetString(actionElem, "name")
            ?? string.Create(CultureInfo.InvariantCulture, $"Action {actionIndex + 1}");
        bool enabled = ThirdPartyImporterSupport.GetBoolean(actionElem, "enabled", "isEnabled") ?? true;
        string itemKey = $"action:streamerbot:{id ?? name.Trim()}";

        ActionState state = new(name.Trim(), platformId, itemKey);
        if (ThirdPartyImporterSupport.TryGetProperty(actionElem, "subActions", out JsonElement subActions) && subActions.ValueKind == JsonValueKind.Array)
        {
            this.MapSubActions(subActions, state, state.Blocks, planDiagnostics, secrets, emittedSecrets);
        }

        string? linkedTrigger = id is not null && primaryTriggerByActionId.TryGetValue(id.Trim(), out string? trigger)
            ? trigger
            : null;
        ProfileTriggerDefinition triggerDef = !string.IsNullOrWhiteSpace(linkedTrigger)
            ? new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.ChatCommand,
                CommandTrigger = linkedTrigger,
            }
            : new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.ExternalTriggerInvoked,
            };

        string? reviewNotes = state.ReviewNotes.Count > 0 ? string.Join(" ", state.ReviewNotes) : null;
        ImportedActionBlockPlan plan = new(
            ItemKey: itemKey,
            ProfileName: name.Trim(),
            TaskName: name.Trim(),
            Trigger: triggerDef,
            Blocks: state.Blocks.AsReadOnly(),
            IsEnabled: enabled && !state.RequiresBroadcasterReview,
            RequiredPermissionKey: state.RequiredPermissionKey,
            BroadcasterOnly: state.BroadcasterOnly,
            RequiresBroadcasterReview: state.RequiresBroadcasterReview,
            ReviewNotes: reviewNotes);

        return new MappedAction(id, plan, state);
    }

    /// <summary>
    /// Recursively maps Streamer.bot sub-action entries into <see cref="ActionBlock"/> steps without ever executing inline C# code.
    /// </summary>
    /// <param name="subActions">JSON array of sub-actions.</param>
    /// <param name="state">Per-action accumulator state.</param>
    /// <param name="target">Target list receiving mapped Action Blocks.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void MapSubActions(
        JsonElement subActions,
        ActionState state,
        List<ActionBlock> target,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        foreach (JsonElement sub in subActions.EnumerateArray())
        {
            if (sub.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string rawType = ThirdPartyImporterSupport.GetString(sub, "$type", "type", "subActionType", "name") ?? string.Empty;
            string compactType = rawType.Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace(".", string.Empty, StringComparison.Ordinal)
                .Replace("_", string.Empty, StringComparison.Ordinal)
                .Replace("-", string.Empty, StringComparison.Ordinal)
                .Replace("#", "SHARP", StringComparison.Ordinal)
                .ToUpperInvariant();

            if (compactType.Contains("EXECUTECSHARP", StringComparison.Ordinal)
                || compactType.Contains("EXECUTECODE", StringComparison.Ordinal)
                || compactType.Contains("CSHARP", StringComparison.Ordinal)
                || compactType.Contains("INLINECODE", StringComparison.Ordinal))
            {
                string subName = ThirdPartyImporterSupport.GetString(sub, "name") ?? "Execute C# Code";
                string? codeSnippet = ThirdPartyImporterSupport.GetString(sub, "byteCode", "code", "source");
                string note = $"Sub-action '{subName}' uses Execute C# Code and was not automatically imported or executed. Review and manually migrate it to a sandboxed script or Action Block.";
                state.RequiresBroadcasterReview = true;
                state.ReviewNotes.Add(note);

                BotMigrationDiagnostic diag = new(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StreamerBotCSharpReview,
                    note,
                    SourceKey: state.ItemKey,
                    SourceFragment: string.IsNullOrWhiteSpace(codeSnippet) ? rawType : codeSnippet);
                state.CommandDiagnostics.Add(diag);
                planDiagnostics.Add(diag);
                continue;
            }

            if (compactType.Contains("SENDMESSAGETOCHANNEL", StringComparison.Ordinal)
                || compactType.Contains("SENDMESSAGE", StringComparison.Ordinal))
            {
                string rawMessage = ThirdPartyImporterSupport.GetString(sub, "message", "text") ?? string.Empty;
                string? explicitPlatform = DetectSubActionPlatform(rawType, sub, state.PlatformId);
                TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                    state.Name,
                    rawMessage,
                    LegacyBotSource.StreamerBot,
                    explicitPlatform,
                    state.ItemKey,
                    tagConverter,
                    slashCommandAnalyzer,
                    planDiagnostics,
                    secrets,
                    emittedSecrets);

                state.RecordOutcome(outcome);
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
                        PlatformId: explicitPlatform));
                }

                continue;
            }

            if (compactType.Contains("DELAY", StringComparison.Ordinal) || compactType.Equals("WAIT", StringComparison.Ordinal))
            {
                int durationMs = ThirdPartyImporterSupport.ParseDelayMilliseconds(
                    sub,
                    ["value", "delayMs", "durationMs", "delay"],
                    ["seconds", "durationSeconds"],
                    defaultMs: 1000);
                target.Add(new DelayActionBlock(durationMs));
                continue;
            }

            if (compactType.Contains("LOGICIF", StringComparison.Ordinal)
                || compactType.Contains("IFELSE", StringComparison.Ordinal)
                || compactType.Equals("IF", StringComparison.Ordinal))
            {
                target.Add(this.MapIfSubAction(sub, state, planDiagnostics, secrets, emittedSecrets));
                continue;
            }

            if (compactType.Contains("OBSSETSCENE", StringComparison.Ordinal)
                || compactType.Contains("SETSCENE", StringComparison.Ordinal))
            {
                string sceneName = ThirdPartyImporterSupport.GetString(sub, "sceneName", "scene", "name") ?? string.Empty;
                target.Add(new PlatformActionBlock(
                    "obs.switch_scene",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["sceneName"] = sceneName,
                    }));
                continue;
            }

            if (compactType.Contains("FETCHURL", StringComparison.Ordinal)
                || compactType.Contains("HTTPREQUEST", StringComparison.Ordinal)
                || compactType.Equals("HTTP", StringComparison.Ordinal))
            {
                string rawUrl = ThirdPartyImporterSupport.GetString(sub, "url") ?? string.Empty;
                TemplateConversionOutcome urlOutcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                    state.Name,
                    rawUrl,
                    LegacyBotSource.StreamerBot,
                    state.PlatformId,
                    state.ItemKey,
                    tagConverter,
                    slashCommandAnalyzer,
                    planDiagnostics,
                    secrets,
                    emittedSecrets);
                state.CommandDiagnostics.AddRange(urlOutcome.CommandDiagnostics);

                string method = (ThirdPartyImporterSupport.GetString(sub, "method") ?? "GET").Trim().ToUpperInvariant();
                Dictionary<string, string> parameters = new(StringComparer.Ordinal)
                {
                    ["url"] = urlOutcome.ConvertedTemplate,
                    ["method"] = method,
                };

                string? body = ThirdPartyImporterSupport.GetString(sub, "body", "payload");
                if (!string.IsNullOrEmpty(body))
                {
                    parameters["body"] = body;
                }

                string? contentType = ThirdPartyImporterSupport.GetString(sub, "contentType");
                if (!string.IsNullOrWhiteSpace(contentType))
                {
                    parameters["contentType"] = contentType.Trim();
                }

                target.Add(new PlatformActionBlock("core.http.request", parameters));
                continue;
            }

            if (compactType.Contains("PLAYSOUND", StringComparison.Ordinal)
                || compactType.Equals("SOUND", StringComparison.Ordinal))
            {
                string? mediaFile = ThirdPartyImporterSupport.GetString(sub, "soundFile", "filePath", "filepath", "file", "mediaFile", "media_file");
                string? message = ThirdPartyImporterSupport.GetString(sub, "message", "name");
                Dictionary<string, string> parameters = new(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(mediaFile))
                {
                    parameters["media_file"] = mediaFile.Trim();
                }

                parameters["message"] = string.IsNullOrWhiteSpace(message)
                    ? mediaFile?.Trim() ?? "Sound alert"
                    : message.Trim();

                double? volume = ThirdPartyImporterSupport.GetDouble(sub, "volume");
                if (volume.HasValue)
                {
                    parameters["volume"] = volume.Value.ToString(CultureInfo.InvariantCulture);
                }

                double? durationSeconds = ThirdPartyImporterSupport.GetDouble(sub, "durationSeconds", "duration_seconds");
                if (durationSeconds.HasValue)
                {
                    parameters["duration_seconds"] = durationSeconds.Value.ToString(CultureInfo.InvariantCulture);
                }

                target.Add(new PlatformActionBlock("overlay.trigger_custom_alert", parameters));
                continue;
            }

            BotMigrationDiagnostic unsupportedDiag = new(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.UnsupportedItem,
                $"Unsupported Streamer.bot sub-action '{(string.IsNullOrWhiteSpace(rawType) ? "unknown" : rawType)}' skipped.",
                SourceKey: state.ItemKey);
            state.CommandDiagnostics.Add(unsupportedDiag);
            planDiagnostics.Add(unsupportedDiag);
        }
    }

    /// <summary>
    /// Maps a Streamer.bot Logic If/Else sub-action into an <see cref="IfActionBlock"/>.
    /// </summary>
    /// <param name="sub">JSON object describing the conditional sub-action.</param>
    /// <param name="state">Per-action accumulator state.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    /// <returns>The constructed <see cref="IfActionBlock"/>.</returns>
    private IfActionBlock MapIfSubAction(
        JsonElement sub,
        ActionState state,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        string rawLeft = ThirdPartyImporterSupport.GetString(sub, "variableName", "left", "input") ?? string.Empty;
        string rawRight = ThirdPartyImporterSupport.GetString(sub, "value", "right") ?? string.Empty;
        string rawOp = ThirdPartyImporterSupport.GetString(sub, "operation", "operator", "op") ?? "==";

        string left = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            state.Name,
            rawLeft,
            LegacyBotSource.StreamerBot,
            state.PlatformId,
            state.ItemKey,
            tagConverter,
            slashCommandAnalyzer,
            planDiagnostics,
            secrets,
            emittedSecrets).ConvertedTemplate;
        string right = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            state.Name,
            rawRight,
            LegacyBotSource.StreamerBot,
            state.PlatformId,
            state.ItemKey,
            tagConverter,
            slashCommandAnalyzer,
            planDiagnostics,
            secrets,
            emittedSecrets).ConvertedTemplate;

        List<ActionBlock> thenBlocks = [];
        if (ThirdPartyImporterSupport.TryGetAnyProperty(sub, out JsonElement thenElem, "thenSubActions", "subActions", "trueBranch")
            && thenElem.ValueKind == JsonValueKind.Array)
        {
            this.MapSubActions(thenElem, state, thenBlocks, planDiagnostics, secrets, emittedSecrets);
        }

        List<ActionBlock> elseBlocks = [];
        if (ThirdPartyImporterSupport.TryGetAnyProperty(sub, out JsonElement elseElem, "elseSubActions", "falseBranch")
            && elseElem.ValueKind == JsonValueKind.Array)
        {
            this.MapSubActions(elseElem, state, elseBlocks, planDiagnostics, secrets, emittedSecrets);
        }

        ActionBlockConditionClause clause = new(left, ThirdPartyImporterSupport.MapComparisonOperator(rawOp), right);
        return new IfActionBlock(
            new ActionBlockConditionGroup([clause]),
            thenBlocks.AsReadOnly(),
            elseBlocks.Count > 0 ? elseBlocks.AsReadOnly() : null);
    }

    /// <summary>
    /// Converts a Streamer.bot command entry (optionally linked to an exported action via <c>actionId</c>) into an <see cref="ImportedCommandPlan"/>.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="actionsById">Mapped actions indexed by action identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void MapCommand(
        JsonElement cmd,
        string platformId,
        Dictionary<string, MappedAction> actionsById,
        List<ImportedCommandPlan> commands,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        List<string> rawTriggers = ThirdPartyImporterSupport.GetStringList(cmd, "commands", "command", "trigger", "name");
        if (rawTriggers.Count == 0)
        {
            return;
        }

        string trigger = ThirdPartyImporterSupport.NormalizeTrigger(rawTriggers[0]);
        if (string.IsNullOrWhiteSpace(trigger))
        {
            return;
        }

        string itemKey = $"command:{trigger}";
        List<string> rawAliases = [.. rawTriggers.Skip(1)];
        rawAliases.AddRange(ThirdPartyImporterSupport.GetStringList(cmd, "aliases", "alias"));
        IReadOnlyList<string> aliases = ThirdPartyImporterSupport.NormalizeAliases(rawAliases, trigger);

        int globalCooldown = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldown", "cooldown") ?? 0);
        int userCooldown = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "userCooldown") ?? 0);
        bool enabled = ThirdPartyImporterSupport.GetBoolean(cmd, "enabled", "isEnabled") ?? true;
        PlatformUserDesignations designations = ThirdPartyImporterSupport.MapPermissionString(
            ThirdPartyImporterSupport.GetString(cmd, "permission", "group"));

        string? actionId = ThirdPartyImporterSupport.GetString(cmd, "actionId");
        if (!string.IsNullOrWhiteSpace(actionId) && actionsById.TryGetValue(actionId.Trim(), out MappedAction? linked))
        {
            bool isSimpleSingleChat = linked.State.Blocks.Count == 1
                && linked.State.Blocks[0] is SendMessageActionBlock
                && !linked.State.HasPrivilegedSlash
                && !linked.State.RequiresBroadcasterReview;
            bool promote = !isSimpleSingleChat && linked.State.Blocks.Count > 0;
            if (linked.State.BroadcasterOnly)
            {
                designations = PlatformUserDesignations.Broadcaster;
            }

            commands.Add(new ImportedCommandPlan(
                ItemKey: itemKey,
                Trigger: trigger,
                ResponseTemplate: linked.State.FirstConvertedMessage ?? string.Empty,
                Aliases: aliases,
                GlobalCooldownSeconds: globalCooldown,
                UserCooldownSeconds: userCooldown,
                RequiredDesignations: designations,
                IsEnabled: enabled && !linked.State.RequiresBroadcasterReview,
                PromoteToActionBlock: promote,
                RequiredActionPermissionKey: linked.State.RequiredPermissionKey,
                BroadcasterOnly: linked.State.BroadcasterOnly,
                PromotedActionBlocks: promote ? linked.State.Blocks.AsReadOnly() : null,
                Diagnostics: linked.State.CommandDiagnostics.Count > 0 ? linked.State.CommandDiagnostics.AsReadOnly() : null,
                OriginalTemplate: linked.State.FirstOriginalMessage));
            return;
        }

        string rawMessage = ThirdPartyImporterSupport.GetString(cmd, "message", "response", "text") ?? string.Empty;
        TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            trigger,
            rawMessage,
            LegacyBotSource.StreamerBot,
            platformId,
            itemKey,
            tagConverter,
            slashCommandAnalyzer,
            planDiagnostics,
            secrets,
            emittedSecrets);

        if (outcome.SlashResult.IsPrivileged && outcome.SlashResult.BroadcasterOnly)
        {
            designations = PlatformUserDesignations.Broadcaster;
        }

        bool promoteInline = outcome.SlashResult.IsPrivileged;
        IReadOnlyList<ActionBlock>? promotedBlocks = promoteInline
            ? ThirdPartyImporterSupport.BuildSlashActionBlocks(outcome.SlashResult)
            : null;

        commands.Add(new ImportedCommandPlan(
            ItemKey: itemKey,
            Trigger: trigger,
            ResponseTemplate: outcome.ConvertedTemplate,
            Aliases: aliases,
            GlobalCooldownSeconds: globalCooldown,
            UserCooldownSeconds: userCooldown,
            RequiredDesignations: designations,
            IsEnabled: enabled,
            PromoteToActionBlock: promoteInline,
            RequiredActionPermissionKey: outcome.SlashResult.RequiredPermissionKey,
            BroadcasterOnly: outcome.SlashResult.BroadcasterOnly,
            PromotedActionBlocks: promotedBlocks,
            Diagnostics: outcome.CommandDiagnostics.Count > 0 ? outcome.CommandDiagnostics : null,
            OriginalTemplate: rawMessage));
    }

    /// <summary>
    /// Parses Streamer.bot timers into <see cref="ImportedTimerPlan"/> entries.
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
            string itemKey = $"timer:streamerbot:{name.Trim()}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                $"timer_{index}",
                rawMessage,
                LegacyBotSource.StreamerBot,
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
            int chatLines = Math.Max(0, ThirdPartyImporterSupport.GetInt32(item, "lines", "chatLines", "minLines") ?? 0);
            bool enabled = ThirdPartyImporterSupport.GetBoolean(item, "enabled", "isEnabled") ?? true;

            timers.Add(new ImportedTimerPlan(
                ItemKey: itemKey,
                PoolName: string.IsNullOrWhiteSpace(name) ? "Streamer.bot Timers" : name.Trim(),
                MessageTemplate: outcome.ConvertedTemplate,
                IntervalSeconds: intervalSeconds,
                MinChatLinesThreshold: chatLines,
                IsEnabled: enabled,
                OriginalTemplate: rawMessage));
            index++;
        }
    }

    /// <summary>
    /// Detects the target platform identifier for a Streamer.bot send-message sub-action.
    /// </summary>
    /// <param name="rawType">Raw sub-action type string.</param>
    /// <param name="sub">Sub-action JSON element.</param>
    /// <param name="defaultPlatformId">Default normalized platform identifier.</param>
    /// <returns>Normalized target platform identifier.</returns>
    private static string DetectSubActionPlatform(string rawType, JsonElement sub, string defaultPlatformId)
    {
        string? explicitPlatform = ThirdPartyImporterSupport.GetString(sub, "platform");
        return !string.IsNullOrWhiteSpace(explicitPlatform)
            ? ThirdPartyImporterSupport.NormalizePlatformId(explicitPlatform)
            : rawType.Contains("YouTube", StringComparison.OrdinalIgnoreCase)
                ? "youtube"
                : rawType.Contains("Discord", StringComparison.OrdinalIgnoreCase)
                    ? "discord"
                    : rawType.Contains("Twitch", StringComparison.OrdinalIgnoreCase)
                        ? "twitch"
                        : defaultPlatformId;
    }

    /// <summary>
    /// Pairs a mapped <see cref="ImportedActionBlockPlan"/> with its identifier and intermediate conversion state.
    /// </summary>
    /// <param name="Id">Optional source action identifier.</param>
    /// <param name="Plan">Resulting standalone Action Block plan.</param>
    /// <param name="State">Accumulated sub-action mapping state.</param>
    private sealed record MappedAction(
        string? Id,
        ImportedActionBlockPlan Plan,
        ActionState State);

    /// <summary>
    /// Accumulates mapped blocks, review flags, templates, and diagnostics while parsing a Streamer.bot action.
    /// </summary>
    /// <param name="name">Display name of the action.</param>
    /// <param name="platformId">Default normalized platform identifier.</param>
    /// <param name="itemKey">Stable item key for diagnostics.</param>
    private sealed class ActionState(string name, string platformId, string itemKey)
    {
        /// <summary>Gets the action display name.</summary>
        public string Name { get; } = name;

        /// <summary>Gets the default normalized platform identifier.</summary>
        public string PlatformId { get; } = platformId;

        /// <summary>Gets the stable item key.</summary>
        public string ItemKey { get; } = itemKey;

        /// <summary>Gets the mapped root Action Block steps.</summary>
        public List<ActionBlock> Blocks { get; } = [];

        /// <summary>Gets the collected broadcaster review notes.</summary>
        public List<string> ReviewNotes { get; } = [];

        /// <summary>Gets the diagnostics accumulated for this action.</summary>
        public List<BotMigrationDiagnostic> CommandDiagnostics { get; } = [];

        /// <summary>Gets the first original pre-conversion chat message template.</summary>
        public string? FirstOriginalMessage { get; private set; }

        /// <summary>Gets the first converted chat message template.</summary>
        public string? FirstConvertedMessage { get; private set; }

        /// <summary>Gets or sets whether broadcaster manual review is required.</summary>
        public bool RequiresBroadcasterReview { get; set; }

        /// <summary>Gets or sets whether any sub-action contained a privileged slash command.</summary>
        public bool HasPrivilegedSlash { get; set; }

        /// <summary>Gets or sets the required permission key for privileged actions.</summary>
        public string? RequiredPermissionKey { get; set; }

        /// <summary>Gets or sets whether execution is restricted strictly to the broadcaster.</summary>
        public bool BroadcasterOnly { get; set; }

        /// <summary>
        /// Records templates and diagnostics from a converted message sub-action.
        /// </summary>
        /// <param name="outcome">Conversion outcome.</param>
        public void RecordOutcome(TemplateConversionOutcome outcome)
        {
            if (this.FirstOriginalMessage is null)
            {
                this.FirstOriginalMessage = outcome.OriginalTemplate;
                this.FirstConvertedMessage = outcome.ConvertedTemplate;
            }

            this.CommandDiagnostics.AddRange(outcome.CommandDiagnostics);
        }
    }
}
