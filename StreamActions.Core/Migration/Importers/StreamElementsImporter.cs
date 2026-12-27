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
/// Imports StreamElements JSON exports containing commands, timers, quotes, counters, and loyalty points.
/// </summary>
/// <param name="tagConverter">The 4-stage legacy tag converter.</param>
/// <param name="slashCommandAnalyzer">The safe and privileged slash command analyzer.</param>
public sealed class StreamElementsImporter(
    LegacyTagMigrationConverter tagConverter,
    SlashCommandMigrationAnalyzer slashCommandAnalyzer) : IBotMigrationImporter
{
    /// <inheritdoc/>
    public LegacyBotSource Source => LegacyBotSource.StreamElements;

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
                this.ParseCommands(root, platformId, commands, diagnostics, secrets, emittedSecrets);
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (ThirdPartyImporterSupport.TryGetProperty(root, "commands", out JsonElement cmdsElem) && cmdsElem.ValueKind == JsonValueKind.Array)
            {
                this.ParseCommands(cmdsElem, platformId, commands, diagnostics, secrets, emittedSecrets);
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
                ThirdPartyImporterSupport.ParseCountersElement(countersElem, "streamelements", counters);
            }

            if (ThirdPartyImporterSupport.TryGetAnyProperty(root, out JsonElement pointsElem, "points", "users", "viewers"))
            {
                ParsePoints(pointsElem, platformId, viewers);
            }
        }
        else
        {
            diagnostics.Add(new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.MalformedRow,
                "StreamElements export root JSON value must be an object or array."));
        }

        return new BotMigrationPlan(
            Source: LegacyBotSource.StreamElements,
            SourceLabel: "StreamElements (JSON)",
            Commands: commands.AsReadOnly(),
            Timers: timers.AsReadOnly(),
            Counters: counters.AsReadOnly(),
            Quotes: quotes.AsReadOnly(),
            Secrets: secrets.AsReadOnly(),
            Viewers: viewers.AsReadOnly(),
            Ranks: [],
            KeyValues: [],
            ActionBlocks: [],
            Diagnostics: diagnostics.AsReadOnly(),
            SkippedTables: []);
    }

    /// <summary>
    /// Parses a StreamElements command array into <see cref="ImportedCommandPlan"/> entries.
    /// </summary>
    /// <param name="array">JSON array of command objects.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="commands">Destination command plan list.</param>
    /// <param name="diagnostics">Plan-level diagnostics list.</param>
    /// <param name="secrets">Plan-level secret plan list.</param>
    /// <param name="emittedSecrets">Deduplication set of emitted secret names.</param>
    private void ParseCommands(
        JsonElement array,
        string platformId,
        List<ImportedCommandPlan> commands,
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
                ThirdPartyImporterSupport.GetString(cmd, "command", "name", "trigger"));
            if (string.IsNullOrWhiteSpace(trigger))
            {
                continue;
            }

            string rawReply = ThirdPartyImporterSupport.GetString(cmd, "reply", "response", "message", "text") ?? string.Empty;
            string itemKey = $"command:{trigger}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                trigger,
                rawReply,
                LegacyBotSource.StreamElements,
                platformId,
                itemKey,
                tagConverter,
                slashCommandAnalyzer,
                diagnostics,
                secrets,
                emittedSecrets);

            PlatformUserDesignations designations = MapAccessLevel(cmd);
            if (outcome.SlashResult.IsPrivileged && outcome.SlashResult.BroadcasterOnly)
            {
                designations = PlatformUserDesignations.Broadcaster;
            }

            (int globalCooldown, int userCooldown) = ParseCooldowns(cmd);
            long cost = Math.Max(0L, ThirdPartyImporterSupport.GetInt64(cmd, "cost") ?? 0L);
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
                PromoteToActionBlock: promote,
                RequiredActionPermissionKey: outcome.SlashResult.RequiredPermissionKey,
                BroadcasterOnly: outcome.SlashResult.BroadcasterOnly,
                PromotedActionBlocks: promotedBlocks,
                Diagnostics: outcome.CommandDiagnostics.Count > 0 ? outcome.CommandDiagnostics : null,
                OriginalTemplate: rawReply));
        }
    }

    /// <summary>
    /// Parses a StreamElements timer array into <see cref="ImportedTimerPlan"/> entries.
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
            string itemKey = $"timer:streamelements:{name.Trim()}";
            TemplateConversionOutcome outcome = ThirdPartyImporterSupport.ConvertTemplateAndAnalyzeSlash(
                $"timer_{index}",
                rawMessage,
                LegacyBotSource.StreamElements,
                platformId,
                itemKey,
                tagConverter,
                slashCommandAnalyzer,
                diagnostics,
                secrets,
                emittedSecrets);

            (int intervalSeconds, StreamStatusRequirement statusRequirement) = ParseTimerSchedule(item);
            int chatLines = Math.Max(0, ThirdPartyImporterSupport.GetInt32(item, "chatLines", "lines") ?? 0);
            bool enabled = ThirdPartyImporterSupport.GetBoolean(item, "enabled", "isEnabled") ?? true;

            timers.Add(new ImportedTimerPlan(
                ItemKey: itemKey,
                PoolName: string.IsNullOrWhiteSpace(name) ? "StreamElements Timers" : name.Trim(),
                MessageTemplate: outcome.ConvertedTemplate,
                IntervalSeconds: intervalSeconds,
                MinChatLinesThreshold: chatLines,
                IsEnabled: enabled,
                StreamStatusRequirement: statusRequirement,
                OriginalTemplate: rawMessage));
            index++;
        }
    }

    /// <summary>
    /// Parses StreamElements quote objects.
    /// </summary>
    /// <param name="array">JSON array of quote objects.</param>
    /// <param name="quotes">Destination quote plan list.</param>
    private static void ParseQuotes(JsonElement array, List<ImportedQuotePlan> quotes)
    {
        int index = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            ImportedQuotePlan? quote = ThirdPartyImporterSupport.ParseQuoteObject(item, index, "streamelements");
            if (quote is not null)
            {
                quotes.Add(quote);
            }

            index++;
        }
    }

    /// <summary>
    /// Parses StreamElements loyalty points records into <see cref="ImportedViewerProfilePlan"/> entries.
    /// </summary>
    /// <param name="element">JSON array or object containing viewer points entries.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="viewers">Destination viewer plan list.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Viewer login handles are canonically lowercase.")]
    private static void ParsePoints(
        JsonElement element,
        string platformId,
        List<ImportedViewerProfilePlan> viewers)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            return;
        }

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
            long? points = ThirdPartyImporterSupport.GetInt64(item, "points", "current", "amount");
            long? watchTimeSeconds = ThirdPartyImporterSupport.GetInt64(item, "watchTimeSeconds");
            if (!watchTimeSeconds.HasValue)
            {
                long? watchTimeMinutes = ThirdPartyImporterSupport.GetInt64(item, "watchtime", "minutes");
                if (watchTimeMinutes.HasValue)
                {
                    watchTimeSeconds = Math.Max(0L, watchTimeMinutes.Value * 60L);
                }
            }

            viewers.Add(new ImportedViewerProfilePlan(
                ItemKey: $"viewer:{platformId}:{login}",
                PlatformId: platformId,
                PlatformUserId: ThirdPartyImporterSupport.GetString(item, "providerId", "id") ?? login,
                Login: login,
                DisplayName: display,
                Points: points,
                WatchTimeSeconds: watchTimeSeconds));
        }
    }

    /// <summary>
    /// Maps StreamElements <c>accessLevel</c> codes (<c>100</c>, <c>250</c>, <c>300</c>, <c>400</c>, <c>500</c>, <c>1000</c>)
    /// to <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <returns>Mapped <see cref="PlatformUserDesignations"/> flags.</returns>
    private static PlatformUserDesignations MapAccessLevel(JsonElement cmd)
    {
        if (ThirdPartyImporterSupport.TryGetProperty(cmd, "accessLevel", out JsonElement accessProp))
        {
            if (accessProp.ValueKind == JsonValueKind.Number && accessProp.TryGetInt32(out int level))
            {
                return level switch
                {
                    >= 1000 => PlatformUserDesignations.Broadcaster,
                    >= 500 => PlatformUserDesignations.Moderator,
                    >= 400 => PlatformUserDesignations.Vip,
                    >= 300 => PlatformUserDesignations.Regular,
                    >= 250 => PlatformUserDesignations.Subscriber | PlatformUserDesignations.Vip,
                    _ => PlatformUserDesignations.Everyone,
                };
            }

            if (accessProp.ValueKind == JsonValueKind.String)
            {
                string? raw = accessProp.GetString();
                return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                    ? parsed switch
                    {
                        >= 1000 => PlatformUserDesignations.Broadcaster,
                        >= 500 => PlatformUserDesignations.Moderator,
                        >= 400 => PlatformUserDesignations.Vip,
                        >= 300 => PlatformUserDesignations.Regular,
                        >= 250 => PlatformUserDesignations.Subscriber | PlatformUserDesignations.Vip,
                        _ => PlatformUserDesignations.Everyone,
                    }
                    : ThirdPartyImporterSupport.MapPermissionString(raw);
            }
        }

        return PlatformUserDesignations.Everyone;
    }

    /// <summary>
    /// Extracts global and per-user cooldowns (in seconds) from a StreamElements command object.
    /// </summary>
    /// <param name="cmd">Command JSON object.</param>
    /// <returns>Tuple of global and per-user cooldowns in seconds.</returns>
    private static (int GlobalSeconds, int UserSeconds) ParseCooldowns(JsonElement cmd)
    {
        if (ThirdPartyImporterSupport.TryGetProperty(cmd, "cooldown", out JsonElement cdProp) && cdProp.ValueKind == JsonValueKind.Object)
        {
            int global = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cdProp, "global") ?? 0);
            int user = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cdProp, "user") ?? 0);
            return (global, user);
        }

        int flatGlobal = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "globalCooldown", "cooldown") ?? 0);
        int flatUser = Math.Max(0, ThirdPartyImporterSupport.GetInt32(cmd, "userCooldown") ?? 0);
        return (flatGlobal, flatUser);
    }

    /// <summary>
    /// Extracts timer interval in seconds and stream status requirement from StreamElements <c>online</c>/<c>offline</c> blocks.
    /// </summary>
    /// <param name="item">Timer JSON object.</param>
    /// <returns>Tuple of interval seconds and stream status requirement.</returns>
    private static (int IntervalSeconds, StreamStatusRequirement StatusRequirement) ParseTimerSchedule(JsonElement item)
    {
        bool onlineDefined = ThirdPartyImporterSupport.TryGetProperty(item, "online", out JsonElement onlineObj) && onlineObj.ValueKind == JsonValueKind.Object;
        bool offlineDefined = ThirdPartyImporterSupport.TryGetProperty(item, "offline", out JsonElement offlineObj) && offlineObj.ValueKind == JsonValueKind.Object;

        bool? onlineEnabled = onlineDefined ? ThirdPartyImporterSupport.GetBoolean(onlineObj, "enabled") : null;
        bool? offlineEnabled = offlineDefined ? ThirdPartyImporterSupport.GetBoolean(offlineObj, "enabled") : null;
        int? onlineIntervalMinutes = onlineDefined ? ThirdPartyImporterSupport.GetInt32(onlineObj, "interval") : null;
        int? offlineIntervalMinutes = offlineDefined ? ThirdPartyImporterSupport.GetInt32(offlineObj, "interval") : null;

        StreamStatusRequirement status = StreamStatusRequirement.Both;
        if (onlineEnabled == true && offlineEnabled == false)
        {
            status = StreamStatusRequirement.OnlineOnly;
        }
        else if (onlineEnabled == false && offlineEnabled == true)
        {
            status = StreamStatusRequirement.OfflineOnly;
        }

        int? explicitSeconds = ThirdPartyImporterSupport.GetInt32(item, "intervalSeconds");
        if (explicitSeconds.HasValue)
        {
            return (Math.Max(10, explicitSeconds.Value), status);
        }

        int? intervalMinutes = onlineIntervalMinutes
            ?? offlineIntervalMinutes
            ?? ThirdPartyImporterSupport.GetInt32(item, "interval");
        return (Math.Max(10, (intervalMinutes ?? 10) * 60), status);
    }

    /// <summary>
    /// Heuristically checks whether a bare JSON array contains StreamElements timer objects instead of command objects.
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

            bool hasCommandField = ThirdPartyImporterSupport.TryGetProperty(item, "command", out _)
                || ThirdPartyImporterSupport.TryGetProperty(item, "reply", out _);
            bool hasTimerField = ThirdPartyImporterSupport.TryGetProperty(item, "online", out _)
                || ThirdPartyImporterSupport.TryGetProperty(item, "offline", out _)
                || ThirdPartyImporterSupport.TryGetProperty(item, "chatLines", out _);
            return !hasCommandField && hasTimerField;
        }

        return false;
    }
}
