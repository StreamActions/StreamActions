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
/// Imports Streamlabs Chatbot <c>.acomg</c> JSON exports containing commands, timers, quotes, counters, currency balances, watch hours, and ranks.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
public sealed class StreamlabsChatbotImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer) : IBotMigrationImporter
{
    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.Streamlabs;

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
            JsonElement container = ThirdPartyImporterSupport.TryGetProperty(root, "data", out JsonElement dataObj) && dataObj.ValueKind == JsonValueKind.Object
                ? dataObj
                : root;

            if (ThirdPartyImporterSupport.TryGetProperty(container, "commands", out JsonElement cmdsElem))
            {
                this.ParseCommandsElement(cmdsElem, platformId, commands, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(container, "timers", out JsonElement timersElem) && timersElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseTimers(timersElem, platformId, timers, diagnostics, secrets, emittedSecrets);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(container, "quotes", out JsonElement quotesElem) && quotesElem.ValueKind == JsonValueKind.Array)
            {
                ParseQuotes(quotesElem, quotes);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(container, "counters", out JsonElement countersElem))
            {
                ThirdPartyImporterSupport.ParseCountersElement(countersElem, "streamlabs", counters);
            }

            if (ThirdPartyImporterSupport.TryGetAnyProperty(container, out JsonElement viewersElem, "currency", "users", "viewers"))
            {
                ParseViewers(viewersElem, platformId, viewers);
            }

            if (ThirdPartyImporterSupport.TryGetProperty(container, "ranks", out JsonElement ranksElem) && ranksElem.ValueKind == JsonValueKind.Array)
            {
                ParseRanks(ranksElem, ranks);
            }
        }
        else
        {
            diagnostics.Add(new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.MalformedRow,
                "Streamlabs Chatbot export root JSON value must be an object or array."));
        }

        return new BotMigrationPlan(
            Source: LegacyBotSource.Streamlabs,
            SourceLabel: "Streamlabs Chatbot (.acomg)",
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
    /// Parses commands from either a JSON array or a dictionary keyed by command trigger.
    /// </summary>
    /// <param name="commandsElement">Commands JSON element.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseCommandsElement(
        JsonElement commandsElement,
        string platformId,
        List<ImportedCommandPlan> commands,
        List<BotMigrationDiagnostic> diagnostics,
        List<ImportedSecretPlan> secrets,
        HashSet<string> emittedSecrets)
    {
        if (commandsElement.ValueKind == JsonValueKind.Array)
        {
            this.ParseCommandsArray(commandsElement, platformId, commands, diagnostics, secrets, emittedSecrets);
        }
        else if (commandsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in commandsElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    this.AddCommand(prop.Value, prop.Name, platformId, commands, diagnostics, secrets, emittedSecrets);
                }
            }
        }
    }

    /// <summary>
    /// Parses a JSON array of Streamlabs command objects.
    /// </summary>
    /// <param name="array">JSON array element.</param>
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
    /// Converts a single Streamlabs command object into an <see cref="ImportedCommandPlan"/>.
    /// </summary>
    /// <param name="cmd">JSON object describing the command.</param>
    /// <param name="fallbackTrigger">Optional dictionary key fallback for the trigger name.</param>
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
            ThirdPartyImporterSupport.GetString(cmd, "command", "name", "trigger") ?? fallbackTrigger);
        if (string.IsNullOrWhiteSpace(trigger))
        {
            return;
        }

        string rawResponse = ThirdPartyImporterSupport.GetString(cmd, "response", "message", "text") ?? string.Empty;
        string itemKey = $"command:{trigger}";
        TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
            trigger,
            rawResponse,
            LegacyBotSource.Streamlabs,
            platformId,
            itemKey,
            tagConverter,
            slashCommandAnalyzer,
            diagnostics,
            secrets,
            emittedSecrets);

        PlatformUserDesignations designations = ParseStreamlabsPermission(cmd);
        if (outcome.SlashResult.IsPrivileged && outcome.SlashResult.BroadcasterOnly)
        {
            designations = PlatformUserDesignations.Broadcaster;
        }

        (int globalCooldown, int userCooldown) = ParseCooldowns(cmd);
        long cost = Math.Max(0L, ThirdPartyImporterSupport.GetInt64(cmd, "cost", "price", "points") ?? 0L);
        bool enabled = ThirdPartyImporterSupport.GetBoolean(cmd, "enabled", "isEnabled") ?? true;
        IReadOnlyList<string> aliases = ThirdPartyImporterSupport.NormalizeAliases(
            ThirdPartyImporterSupport.GetStringList(cmd, "aliases", "alias"),
            trigger);
        string? boundCounter = ThirdPartyImporterSupport.GetString(cmd, "counter");
        bool promote = outcome.SlashResult.IsPrivileged;
        IReadOnlyList<ActionBlock>? promotedBlocks = promote
            ? ThirdPartyImporterSupport.BuildSlashActionBlocks(outcome.SlashResult)
            : null;

        commands.Add(new ImportedCommandPlan(
            ItemKey: itemKey,
            Trigger: trigger,
            ResponseTemplate: outcome.ConvertedTemplate,
            Aliases: aliases,
            GlobalCooldownSeconds: globalCooldown,
            UserCooldownSeconds: userCooldown,
            CostPoints: cost,
            RequiredDesignations: designations,
            IsEnabled: enabled,
            LockModeratorEdits: outcome.TagResult.LockModeratorEdits,
            StreamStatusRequirement: outcome.TagResult.StreamStatusRequirement,
            AllowedUsers: outcome.TagResult.AllowedUsers.Count > 0 ? outcome.TagResult.AllowedUsers : null,
            AllowedGames: outcome.TagResult.AllowedGames.Count > 0 ? outcome.TagResult.AllowedGames : null,
            MinRequiredArgs: outcome.TagResult.MinRequiredArgs,
            BoundCounterName: string.IsNullOrWhiteSpace(boundCounter) ? null : boundCounter.Trim(),
            CounterUsageBehavior: string.IsNullOrWhiteSpace(boundCounter) ? CounterUsageBehavior.None : CounterUsageBehavior.ReadOnly,
            PromoteToActionBlock: promote,
            RequiredActionPermissionKey: outcome.SlashResult.RequiredPermissionKey,
            BroadcasterOnly: outcome.SlashResult.BroadcasterOnly,
            PromotedActionBlocks: promotedBlocks,
            Diagnostics: outcome.CommandDiagnostics.Count > 0 ? outcome.CommandDiagnostics : null,
            OriginalTemplate: rawResponse));
    }

    /// <summary>
    /// Parses Streamlabs timers into <see cref="ImportedTimerPlan"/> entries.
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

            string rawMessage = ThirdPartyImporterSupport.GetString(item, "response", "message", "text") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawMessage))
            {
                continue;
            }

            string name = ThirdPartyImporterSupport.GetString(item, "name", "pool")
                ?? string.Create(CultureInfo.InvariantCulture, $"timer_{index}");
            string itemKey = $"timer:streamlabs:{name.Trim()}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                $"timer_{index}",
                rawMessage,
                LegacyBotSource.Streamlabs,
                platformId,
                itemKey,
                tagConverter,
                slashCommandAnalyzer,
                diagnostics,
                secrets,
                emittedSecrets);

            int intervalSeconds = ParseTimerIntervalSeconds(item);
            int minLines = Math.Max(0, ThirdPartyImporterSupport.GetInt32(item, "lines", "chatLines", "minLines") ?? 0);
            bool enabled = ThirdPartyImporterSupport.GetBoolean(item, "enabled", "isEnabled") ?? true;

            timers.Add(new ImportedTimerPlan(
                ItemKey: itemKey,
                PoolName: string.IsNullOrWhiteSpace(name) ? "Streamlabs Timers" : name.Trim(),
                MessageTemplate: outcome.ConvertedTemplate,
                IntervalSeconds: intervalSeconds,
                MinChatLinesThreshold: minLines,
                IsEnabled: enabled,
                OriginalTemplate: rawMessage));
            index++;
        }
    }

    /// <summary>
    /// Parses Streamlabs quotes from a JSON array.
    /// </summary>
    /// <param name="array">JSON array of quote objects.</param>
    /// <param name="quotes">Destination quote plan list.</param>
    private static void ParseQuotes(JsonElement array, List<ImportedQuotePlan> quotes)
    {
        int index = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            ImportedQuotePlan? quote = ThirdPartyImporterSupport.ParseQuoteObject(item, index, "streamlabs");
            if (quote is not null)
            {
                quotes.Add(quote);
            }

            index++;
        }
    }

    /// <summary>
    /// Parses Streamlabs currency balances and watch hours into <see cref="ImportedViewerProfilePlan"/> entries.
    /// </summary>
    /// <param name="element">JSON array or dictionary of viewer currency entries.</param>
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

                AddViewer(item, fallbackUsername: null, platformId, viewers);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in element.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    AddViewer(prop.Value, prop.Name, platformId, viewers);
                }
                else if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt64(out long points))
                {
                    string display = prop.Name.Trim();
                    string login = display.ToLowerInvariant();
                    if (!string.IsNullOrWhiteSpace(login))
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
    }

    /// <summary>
    /// Adds a single Streamlabs viewer entry to <paramref name="viewers"/>.
    /// </summary>
    /// <param name="item">JSON object describing the viewer.</param>
    /// <param name="fallbackUsername">Optional dictionary key fallback for the username.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="viewers">Destination viewer plan list.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Viewer login handles are canonically lowercase.")]
    private static void AddViewer(
        JsonElement item,
        string? fallbackUsername,
        string platformId,
        List<ImportedViewerProfilePlan> viewers)
    {
        string? rawName = ThirdPartyImporterSupport.GetString(item, "username", "user", "name", "login") ?? fallbackUsername;
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return;
        }

        string display = ThirdPartyImporterSupport.GetString(item, "displayName") ?? rawName.Trim();
        string login = rawName.Trim().ToLowerInvariant();
        long? points = ThirdPartyImporterSupport.GetInt64(item, "points", "currency", "amount", "balance");
        long? watchTimeSeconds = ThirdPartyImporterSupport.GetInt64(item, "watchTimeSeconds", "seconds");
        if (!watchTimeSeconds.HasValue)
        {
            double? hours = ThirdPartyImporterSupport.GetDouble(item, "hours", "watchTimeHours");
            if (hours.HasValue)
            {
                watchTimeSeconds = Math.Max(0L, (long)Math.Round(hours.Value * 3600d, MidpointRounding.AwayFromZero));
            }
        }

        viewers.Add(new ImportedViewerProfilePlan(
            ItemKey: $"viewer:{platformId}:{login}",
            PlatformId: platformId,
            PlatformUserId: ThirdPartyImporterSupport.GetString(item, "userId", "id") ?? login,
            Login: login,
            DisplayName: display,
            Points: points,
            WatchTimeSeconds: watchTimeSeconds));
    }

    /// <summary>
    /// Parses Streamlabs loyalty rank tiers from a JSON array.
    /// </summary>
    /// <param name="array">JSON array of rank tier objects.</param>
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
            int minLevel = ThirdPartyImporterSupport.GetInt32(item, "minLevel", "level", "points") ?? hours ?? index;
            long? watchTimeSeconds = hours.HasValue ? Math.Max(0L, hours.Value * 3600L) : null;

            ranks.Add(new ImportedRankTierPlan(
                ItemKey: $"rank:streamlabs:{minLevel}:{title.Trim()}",
                MinLevel: Math.Max(0, minLevel),
                Title: title.Trim(),
                RequiredWatchTimeSeconds: watchTimeSeconds));
            index++;
        }
    }

    /// <summary>
    /// Maps a Streamlabs permission field (string or numeric code) to <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <returns>Mapped <see cref="PlatformUserDesignations"/> flags.</returns>
    private static PlatformUserDesignations ParseStreamlabsPermission(JsonElement cmd)
    {
        if (ThirdPartyImporterSupport.TryGetProperty(cmd, "permission", out JsonElement permProp)
            || ThirdPartyImporterSupport.TryGetProperty(cmd, "userLevel", out permProp))
        {
            if (permProp.ValueKind == JsonValueKind.Number && permProp.TryGetInt32(out int code))
            {
                return code switch
                {
                    1 => PlatformUserDesignations.Regular,
                    2 => PlatformUserDesignations.Subscriber,
                    3 => PlatformUserDesignations.Moderator,
                    4 => PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator,
                    5 => PlatformUserDesignations.Broadcaster,
                    6 => PlatformUserDesignations.Vip,
                    _ => PlatformUserDesignations.Everyone,
                };
            }

            if (permProp.ValueKind == JsonValueKind.String)
            {
                return ThirdPartyImporterSupport.MapPermissionString(permProp.GetString());
            }
        }

        return PlatformUserDesignations.Everyone;
    }

    /// <summary>
    /// Parses Streamlabs command global and per-user cooldowns expressed in either seconds or minutes.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <returns>Tuple of global and per-user cooldowns in seconds.</returns>
    private static (int GlobalSeconds, int UserSeconds) ParseCooldowns(JsonElement cmd)
    {
        string? unit = ThirdPartyImporterSupport.GetString(cmd, "cooldownUnit", "cdUnit");
        bool unitIsMinutes = !string.IsNullOrWhiteSpace(unit)
            && (unit.Equals("minutes", StringComparison.OrdinalIgnoreCase)
                || unit.Equals("minute", StringComparison.OrdinalIgnoreCase)
                || unit.Equals("min", StringComparison.OrdinalIgnoreCase)
                || unit.Equals("m", StringComparison.OrdinalIgnoreCase));

        int multiplier = unitIsMinutes ? 60 : 1;

        int? globalSeconds = ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldownSeconds", "cooldownSeconds");
        if (!globalSeconds.HasValue)
        {
            int? globalMinutes = ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldownMinutes", "cooldownMinutes");
            if (globalMinutes.HasValue)
            {
                globalSeconds = globalMinutes.Value * 60;
            }
            else
            {
                int? rawGlobal = ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldown", "cooldown", "cd");
                globalSeconds = rawGlobal.HasValue ? rawGlobal.Value * multiplier : 0;
            }
        }

        int? userSeconds = ThirdPartyImporterSupport.GetInt32(cmd, "userCooldownSeconds");
        if (!userSeconds.HasValue)
        {
            int? userMinutes = ThirdPartyImporterSupport.GetInt32(cmd, "userCooldownMinutes");
            if (userMinutes.HasValue)
            {
                userSeconds = userMinutes.Value * 60;
            }
            else
            {
                int? rawUser = ThirdPartyImporterSupport.GetInt32(cmd, "userCooldown", "userCd");
                userSeconds = rawUser.HasValue ? rawUser.Value * multiplier : 0;
            }
        }

        return (Math.Max(0, globalSeconds.Value), Math.Max(0, userSeconds.Value));
    }

    /// <summary>
    /// Parses a Streamlabs timer interval into seconds, treating bare <c>interval</c> values as minutes unless overridden by <c>intervalUnit</c>.
    /// </summary>
    /// <param name="item">Timer JSON object.</param>
    /// <returns>Interval in seconds (minimum 10).</returns>
    private static int ParseTimerIntervalSeconds(JsonElement item)
    {
        int? seconds = ThirdPartyImporterSupport.GetInt32(item, "intervalSeconds");
        if (seconds.HasValue)
        {
            return Math.Max(10, seconds.Value);
        }

        int? minutes = ThirdPartyImporterSupport.GetInt32(item, "intervalMinutes");
        if (minutes.HasValue)
        {
            return Math.Max(10, minutes.Value * 60);
        }

        int? rawInterval = ThirdPartyImporterSupport.GetInt32(item, "interval");
        if (!rawInterval.HasValue)
        {
            return 600;
        }

        string? unit = ThirdPartyImporterSupport.GetString(item, "intervalUnit");
        bool isSeconds = !string.IsNullOrWhiteSpace(unit)
            && unit.StartsWith("sec", StringComparison.OrdinalIgnoreCase);

        return Math.Max(10, isSeconds ? rawInterval.Value : rawInterval.Value * 60);
    }
}
