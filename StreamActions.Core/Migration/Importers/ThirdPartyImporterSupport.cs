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

using StreamActions.Core.Http;
using StreamActions.Core.Migration.Readers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Migration.Importers;

/// <summary>
/// Holds the output of converting a single legacy command or timer template and analyzing it for slash commands.
/// </summary>
/// <param name="OriginalTemplate">The raw pre-conversion template string.</param>
/// <param name="ConvertedTemplate">The converted StreamActions <c>{tag}</c> template string with normalized lowercase secret references.</param>
/// <param name="TagResult">The full result returned by <see cref="LegacyTagMigrationConverter"/>.</param>
/// <param name="SlashResult">The result returned by <see cref="SlashCommandMigrationAnalyzer"/>.</param>
/// <param name="CommandDiagnostics">Per-item diagnostics collected for this template.</param>
internal sealed record TemplateConversionOutcome(
    string OriginalTemplate,
    string ConvertedTemplate,
    LegacyCommandMigrationResult TagResult,
    SlashCommandAnalysisResult SlashResult,
    IReadOnlyList<BotMigrationDiagnostic> CommandDiagnostics);

/// <summary>
/// Shared input reading, template conversion, slash command analysis, secret extraction, and JSON parsing helpers
/// used by third-party bot migration importers.
/// </summary>
internal static partial class ThirdPartyImporterSupport
{
    /// <summary>
    /// Matches <c>$secret.&lt;name&gt;</c> placeholders inside converted command templates.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"\$secret\.(?<name>[A-Za-z0-9_.-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SecretReferenceRegex();

    /// <summary>
    /// Matches HTTP or HTTPS URLs inside converted templates for host allowlist extraction.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"https?://(?<host>[^/\s""'{}<>?]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlHostRegex();

    /// <summary>
    /// Matches characters disallowed in normalized lowercase secret names.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"[^a-z0-9_.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidSecretCharsRegex();

    /// <summary>
    /// Normalizes a target platform identifier to trimmed lowercase, defaulting to <c>twitch</c>.
    /// </summary>
    /// <param name="defaultPlatformId">Raw platform identifier from the migration request.</param>
    /// <returns>Normalized lowercase platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are canonically lowercase.")]
    public static string NormalizePlatformId(string? defaultPlatformId) =>
        string.IsNullOrWhiteSpace(defaultPlatformId)
            ? "twitch"
            : defaultPlatformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Normalizes a command trigger to trimmed lowercase without a leading <c>!</c>.
    /// </summary>
    /// <param name="raw">Raw command trigger.</param>
    /// <returns>Normalized trigger string.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Command triggers are canonically lowercase.")]
    public static string NormalizeTrigger(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? string.Empty
            : raw.Trim().TrimStart('!').ToLowerInvariant();

    /// <summary>
    /// Normalizes a raw secret name into lowercase matching <c>^[a-z0-9_.-]{1,128}$</c>.
    /// </summary>
    /// <param name="rawName">Raw secret name.</param>
    /// <param name="fallback">Fallback name when sanitization yields an empty string.</param>
    /// <returns>Normalized lowercase secret name.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Secret names must be lowercase matching ^[a-z0-9_.-]{1,128}$.")]
    public static string NormalizeSecretName(string? rawName, string fallback = "api_token")
    {
        string trimmed = string.IsNullOrWhiteSpace(rawName) ? fallback : rawName.Trim().ToLowerInvariant();
        string sanitized = InvalidSecretCharsRegex().Replace(trimmed, "_").Trim('_', '.', '-');
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            sanitized = fallback;
        }

        return sanitized.Length > 128
            ? sanitized[..128].TrimEnd('_', '.', '-')
            : sanitized;
    }

    /// <summary>
    /// Reads bounded UTF-8 text from <see cref="BotMigrationRequest.RawTextPayload"/>, <see cref="BotMigrationRequest.PrimaryStream"/>,
    /// or <see cref="BotMigrationRequest.PrimaryFilePath"/>.
    /// </summary>
    /// <param name="request">The migration request supplying the input source.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The decoded UTF-8 text payload.</returns>
    /// <exception cref="InvalidDataException">Thrown when the input exceeds <see cref="BotMigrationRequest.MaxDecompressedBytes"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when no input source is provided.</exception>
    public static async ValueTask<string> ReadRawTextAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        long maxBytes = request.MaxDecompressedBytes > 0
            ? request.MaxDecompressedBytes
            : BotMigrationRequest.DefaultMaxDecompressedBytes;

        if (!string.IsNullOrWhiteSpace(request.RawTextPayload))
        {
            long byteCount = Encoding.UTF8.GetByteCount(request.RawTextPayload);
            return byteCount > maxBytes
                ? throw new InvalidDataException($"Raw text payload exceeds the maximum allowed size of {maxBytes} bytes.")
                : StripBom(request.RawTextPayload);
        }

        if (request.PrimaryStream is not null)
        {
            BoundedDecompressionStream bounded = new(request.PrimaryStream, maxBytes, leaveOpen: true);
            await using (bounded.ConfigureAwait(false))
            {
                using StreamReader reader = new(bounded, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
                string text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                return StripBom(text);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.PrimaryFilePath))
        {
            FileStream fileStream = new(request.PrimaryFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using (fileStream.ConfigureAwait(false))
            {
                BoundedDecompressionStream bounded = new(fileStream, maxBytes, leaveOpen: true);
                await using (bounded.ConfigureAwait(false))
                {
                    using StreamReader reader = new(bounded, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
                    string text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                    return StripBom(text);
                }
            }
        }

        throw new ArgumentException("Either RawTextPayload, PrimaryStream, or PrimaryFilePath must be supplied.", nameof(request));
    }

    /// <summary>
    /// Reads bounded UTF-8 text from <paramref name="request"/> and parses it as a <see cref="JsonDocument"/>.
    /// </summary>
    /// <param name="request">The migration request supplying JSON content.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="JsonDocument"/>.</returns>
    public static async ValueTask<JsonDocument> ParseJsonDocumentAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken)
    {
        string text = await ReadRawTextAsync(request, cancellationToken).ConfigureAwait(false);
        return ParseJsonDocumentFromText(text);
    }

    /// <summary>
    /// Parses a JSON string (with optional UTF-8 BOM stripped) into a <see cref="JsonDocument"/>.
    /// </summary>
    /// <param name="text">Raw JSON text.</param>
    /// <returns>The parsed <see cref="JsonDocument"/>.</returns>
    public static JsonDocument ParseJsonDocumentFromText(string text)
    {
        string cleaned = StripBom(text).Trim();
        return JsonDocument.Parse(cleaned, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
    }

    /// <summary>
    /// Removes a leading UTF-8 byte order mark character when present.
    /// </summary>
    /// <param name="text">Input text.</param>
    /// <returns>Text without a leading BOM.</returns>
    public static string StripBom(string text) =>
        text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    /// <summary>
    /// Converts a legacy command or timer template via <see cref="LegacyTagMigrationConverter"/>, normalizes secret references,
    /// extracts <see cref="ImportedSecretPlan"/> entries with validated host patterns, and analyzes leading slash commands via
    /// <see cref="SlashCommandMigrationAnalyzer"/>.
    /// </summary>
    /// <param name="trigger">Normalized trigger or logical item name.</param>
    /// <param name="rawTemplate">Raw pre-conversion template text.</param>
    /// <param name="source">Source bot ecosystem.</param>
    /// <param name="platformId">Normalized target platform identifier.</param>
    /// <param name="itemKey">Stable plan item key attached to diagnostics.</param>
    /// <param name="tagConverter">The 4-stage legacy tag converter.</param>
    /// <param name="slashCommandAnalyzer">The slash command analyzer.</param>
    /// <param name="planDiagnostics">Plan-level diagnostics accumulator.</param>
    /// <param name="secretPlans">Plan-level secret plans accumulator.</param>
    /// <param name="emittedSecrets">Set of lowercase secret names already added to <paramref name="secretPlans"/>.</param>
    /// <returns>A <see cref="TemplateConversionOutcome"/> summarizing conversion results and diagnostics.</returns>
    public static TemplateConversionOutcome ConvertTemplateAndAnalyzeSlash(
        string trigger,
        string rawTemplate,
        LegacyBotSource source,
        string platformId,
        string itemKey,
        LegacyTagMigrationConverter tagConverter,
        SlashCommandMigrationAnalyzer slashCommandAnalyzer,
        List<BotMigrationDiagnostic> planDiagnostics,
        List<ImportedSecretPlan> secretPlans,
        HashSet<string> emittedSecrets)
    {
        LegacyCommandMigrationResult tagResult = tagConverter.Convert(new LegacyCommandMigrationRequest(
            trigger,
            rawTemplate,
            source,
            platformId));

        string convertedTemplate = NormalizeSecretReferencesInTemplate(tagResult.ConvertedTemplate);
        List<BotMigrationDiagnostic> itemDiagnostics = [];

        foreach (MigrationDiagnostic diag in tagResult.Diagnostics)
        {
            BotMigrationDiagnostic mappedDiag = new(
                diag.Severity,
                BotMigrationDiagnosticCode.LegacyTagNotice,
                diag.Message,
                SourceKey: itemKey,
                SourceFragment: diag.SourceFragment);
            itemDiagnostics.Add(mappedDiag);
            planDiagnostics.Add(mappedDiag);
        }

        foreach (DiscoveredSecretReference secretRef in tagResult.DiscoveredSecrets)
        {
            string secretName = NormalizeSecretName(secretRef.SecretName);
            if (!emittedSecrets.Add(secretName))
            {
                continue;
            }

            List<string> hostPatterns = CollectValidatedHosts(secretRef.AllowedHostPatterns, convertedTemplate);
            if (hostPatterns.Count == 0)
            {
                BotMigrationDiagnostic pendingDiag = new(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.SecretHostAllowlistPending,
                    $"Secret '$secret.{secretName}' has no discovered allowed host patterns. Specify host patterns before committing.",
                    SourceKey: $"secret:{secretName}");
                itemDiagnostics.Add(pendingDiag);
                planDiagnostics.Add(pendingDiag);
            }

            secretPlans.Add(new ImportedSecretPlan(
                ItemKey: $"secret:{secretName}",
                SecretName: secretName,
                PlaintextValue: string.Empty,
                AllowedHostPatterns: hostPatterns.AsReadOnly(),
                SourceCommandTrigger: trigger));
        }

        SlashCommandAnalysisResult slashResult = slashCommandAnalyzer.Analyze(convertedTemplate, platformId, itemKey);
        if (slashResult.IsPrivileged && slashResult.Diagnostic is not null)
        {
            itemDiagnostics.Add(slashResult.Diagnostic);
            planDiagnostics.Add(slashResult.Diagnostic);
        }

        return new TemplateConversionOutcome(
            OriginalTemplate: rawTemplate,
            ConvertedTemplate: convertedTemplate,
            TagResult: tagResult,
            SlashResult: slashResult,
            CommandDiagnostics: itemDiagnostics.AsReadOnly());
    }

    /// <summary>
    /// Builds the promoted Action Block step(s) for a privileged slash command analysis result.
    /// </summary>
    /// <param name="slashResult">Slash command analysis result.</param>
    /// <returns>A list containing the typed <see cref="PlatformActionBlock"/> or scoped <see cref="SendMessageActionBlock"/>.</returns>
    public static IReadOnlyList<ActionBlock> BuildSlashActionBlocks(SlashCommandAnalysisResult slashResult) =>
        slashResult.PlatformActionBlock is not null
            ? [slashResult.PlatformActionBlock]
            : slashResult.ScopedSendMessageBlock is not null
                ? [slashResult.ScopedSendMessageBlock]
                : [];

    /// <summary>
    /// Rewrites any <c>$secret.&lt;NAME&gt;</c> placeholder inside <paramref name="template"/> to lowercase.
    /// </summary>
    /// <param name="template">Converted template text.</param>
    /// <returns>Template text with normalized lowercase secret names.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Secret names must be lowercase matching ^[a-z0-9_.-]{1,128}$.")]
    public static string NormalizeSecretReferencesInTemplate(string template) =>
        string.IsNullOrEmpty(template) || !template.Contains("$secret.", StringComparison.Ordinal)
            ? template
            : SecretReferenceRegex().Replace(template, match =>
            {
                string rawName = match.Groups["name"].Value;
                return string.Concat("$secret.", NormalizeSecretName(rawName));
            });

    /// <summary>
    /// Collects, validates, and deduplicates outbound host patterns from discovered secret references and URLs inside <paramref name="template"/>.
    /// </summary>
    /// <param name="rawHosts">Host patterns extracted by <see cref="LegacyTagMigrationConverter"/>.</param>
    /// <param name="template">Converted template text to scan for HTTP/HTTPS URLs.</param>
    /// <returns>Deduplicated validated host patterns.</returns>
    public static List<string> CollectValidatedHosts(IEnumerable<string> rawHosts, string template)
    {
        List<string> hosts = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (string rawHost in rawHosts)
        {
            TryAddValidatedHost(rawHost, seen, hosts);
        }

        if (!string.IsNullOrWhiteSpace(template))
        {
            foreach (Match match in UrlHostRegex().Matches(template))
            {
                string rawHost = match.Groups["host"].Value.Trim();
                int portIndex = rawHost.IndexOf(':', StringComparison.Ordinal);
                if (portIndex > 0)
                {
                    rawHost = rawHost[..portIndex];
                }

                TryAddValidatedHost(rawHost, seen, hosts);
            }
        }

        return hosts;
    }

    /// <summary>
    /// Attempts to validate and add a single host pattern into the deduplicated destination list.
    /// </summary>
    /// <param name="rawHost">Candidate host pattern.</param>
    /// <param name="seen">Set of already added patterns.</param>
    /// <param name="hosts">Destination list of valid patterns.</param>
    private static void TryAddValidatedHost(string rawHost, HashSet<string> seen, List<string> hosts)
    {
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            return;
        }

        try
        {
            string normalized = HostPatternMatcher.NormalizeAndValidatePattern(rawHost);
            if (seen.Add(normalized))
            {
                hosts.Add(normalized);
            }
        }
        catch (ArgumentException)
        {
            // Skip non-literal or templated host tokens that cannot be validated statically.
        }
    }

    /// <summary>
    /// Normalizes a collection of command alias strings, deduplicating entries and excluding the primary trigger.
    /// </summary>
    /// <param name="rawAliases">Raw alias strings.</param>
    /// <param name="primaryTrigger">Normalized primary command trigger.</param>
    /// <returns>Deduplicated normalized alias list.</returns>
    public static IReadOnlyList<string> NormalizeAliases(IEnumerable<string> rawAliases, string primaryTrigger)
    {
        List<string> aliases = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string rawAlias in rawAliases)
        {
            string alias = NormalizeTrigger(rawAlias);
            if (!string.IsNullOrEmpty(alias)
                && !string.Equals(alias, primaryTrigger, StringComparison.OrdinalIgnoreCase)
                && seen.Add(alias))
            {
                aliases.Add(alias);
            }
        }

        return aliases.AsReadOnly();
    }

    /// <summary>
    /// Maps a legacy permission or user-level string to <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="rawPermission">Raw permission name from a third-party bot export.</param>
    /// <returns>The mapped <see cref="PlatformUserDesignations"/> value.</returns>
    public static PlatformUserDesignations MapPermissionString(string? rawPermission) =>
        string.IsNullOrWhiteSpace(rawPermission)
            ? PlatformUserDesignations.Everyone
            : rawPermission.Trim().ToUpperInvariant() switch
            {
                "BROADCASTER" or "CASTER" or "OWNER" or "STREAMER" or "HOST" or "ADMIN" or "SUPERUSER" => PlatformUserDesignations.Broadcaster,
                "EDITOR" => PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator,
                "MODERATOR" or "MOD" or "MODS" => PlatformUserDesignations.Moderator,
                "VIP" or "VIPS" => PlatformUserDesignations.Vip,
                "SUBSCRIBER" or "SUB" or "SUBS" or "SPONSOR" or "MEMBER" => PlatformUserDesignations.Subscriber,
                "SUBSCRIBER_OR_VIP" or "SUB_VIP" => PlatformUserDesignations.Subscriber | PlatformUserDesignations.Vip,
                "REGULAR" or "REGULARS" => PlatformUserDesignations.Regular,
                "FOLLOWER" or "FOLLOWERS" => PlatformUserDesignations.Follower,
                _ => PlatformUserDesignations.Everyone,
            };

    /// <summary>
    /// Maps a legacy conditional operator token to <see cref="ActionBlockComparisonOperator"/>.
    /// </summary>
    /// <param name="rawOperator">Raw operator token from an exported conditional action.</param>
    /// <returns>The matching <see cref="ActionBlockComparisonOperator"/>.</returns>
    public static ActionBlockComparisonOperator MapComparisonOperator(string? rawOperator) =>
        string.IsNullOrWhiteSpace(rawOperator)
            ? ActionBlockComparisonOperator.Equals
            : rawOperator.Trim().ToUpperInvariant() switch
            {
                "==" or "=" or "EQ" or "EQUALS" or "IS" or "EQUAL" => ActionBlockComparisonOperator.Equals,
                "!=" or "<>" or "NE" or "NEQ" or "NOTEQUALS" or "ISNOT" or "NOT_EQUALS" or "DOESNOTEQUAL" => ActionBlockComparisonOperator.NotEquals,
                ">" or "GT" or "GREATERTHAN" or "GREATER" or "GREATER_THAN" => ActionBlockComparisonOperator.GreaterThan,
                ">=" or "GTE" or "GREATERTHANOREQUAL" or "GREATER_THAN_OR_EQUAL" => ActionBlockComparisonOperator.GreaterThanOrEqual,
                "<" or "LT" or "LESSTHAN" or "LESS" or "LESS_THAN" => ActionBlockComparisonOperator.LessThan,
                "<=" or "LTE" or "LESSTHANOREQUAL" or "LESS_THAN_OR_EQUAL" => ActionBlockComparisonOperator.LessThanOrEqual,
                "CONTAINS" or "INCLUDES" => ActionBlockComparisonOperator.Contains,
                "NOTCONTAINS" or "NOT_CONTAINS" or "DOESNOTCONTAIN" => ActionBlockComparisonOperator.NotContains,
                "IN" => ActionBlockComparisonOperator.In,
                "NOTIN" or "NOT_IN" => ActionBlockComparisonOperator.NotIn,
                "REGEX" or "MATCHES" or "MATCHESREGEX" or "MATCHES_REGEX" => ActionBlockComparisonOperator.MatchesRegex,
                "NOTREGEX" or "NOTMATCHES" or "NOTMATCHESREGEX" or "NOT_MATCHES_REGEX" => ActionBlockComparisonOperator.NotMatchesRegex,
                _ => ActionBlockComparisonOperator.Equals,
            };

    /// <summary>
    /// Attempts to find a named property on a JSON object using case-insensitive comparison.
    /// </summary>
    /// <param name="element">Candidate JSON element.</param>
    /// <param name="propertyName">Property name to look up.</param>
    /// <param name="value">Receives the matched property value.</param>
    /// <returns><see langword="true"/> when found; otherwise, <see langword="false"/>.</returns>
    public static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in element.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Reads the first matching string property value from a JSON object.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>The first matching string representation, or <see langword="null"/>.</returns>
    public static string? GetString(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }

            if (prop.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                return prop.GetRawText();
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the first matching 32-bit integer property value from a JSON object.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>The parsed integer value, or <see langword="null"/>.</returns>
    public static int? GetInt32(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number)
            {
                if (prop.TryGetInt32(out int intVal))
                {
                    return intVal;
                }

                if (prop.TryGetDouble(out double dblVal))
                {
                    return (int)Math.Round(dblVal, MidpointRounding.AwayFromZero);
                }
            }

            if (prop.ValueKind == JsonValueKind.String
                && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the first matching 64-bit integer property value from a JSON object.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>The parsed integer value, or <see langword="null"/>.</returns>
    public static long? GetInt64(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number)
            {
                if (prop.TryGetInt64(out long longVal))
                {
                    return longVal;
                }

                if (prop.TryGetDouble(out double dblVal))
                {
                    return (long)Math.Round(dblVal, MidpointRounding.AwayFromZero);
                }
            }

            if (prop.ValueKind == JsonValueKind.String
                && long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the first matching floating-point property value from a JSON object.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>The parsed double value, or <see langword="null"/>.</returns>
    public static double? GetDouble(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out double dblVal))
            {
                return dblVal;
            }

            if (prop.ValueKind == JsonValueKind.String
                && double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the first matching boolean property value from a JSON object.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>The parsed boolean value, or <see langword="null"/>.</returns>
    public static bool? GetBoolean(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return prop.GetBoolean();
            }

            if (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out bool parsed))
            {
                return parsed;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int num))
            {
                return num != 0;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads a string list from a JSON property that may be either an array of strings or a comma/semicolon-separated string.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>List of non-empty trimmed string items.</returns>
    public static List<string> GetStringList(JsonElement element, params string[] names)
    {
        List<string> results = [];
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in prop.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string? value = item.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            results.Add(value.Trim());
                        }
                    }
                }

                return results;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                string? raw = prop.GetString();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    foreach (string part in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        results.Add(part);
                    }
                }

                return results;
            }
        }

        return results;
    }

    /// <summary>
    /// Parses a timestamp from a JSON property supporting Unix seconds, Unix milliseconds, or ISO-8601 strings.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/>.</returns>
    public static DateTimeOffset? GetTimestamp(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetProperty(element, name, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out long unix))
            {
                return unix > 10_000_000_000L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(unix)
                    : DateTimeOffset.FromUnixTimeSeconds(unix);
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                string? raw = prop.GetString();
                if (!string.IsNullOrWhiteSpace(raw)
                    && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed))
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Parses a quote array entry or object entry into an <see cref="ImportedQuotePlan"/>.
    /// </summary>
    /// <param name="quoteElement">JSON object representing the quote.</param>
    /// <param name="index">Zero-based quote index used for fallback item keys.</param>
    /// <param name="sourcePrefix">Source prefix for stable item keys.</param>
    /// <returns>The parsed <see cref="ImportedQuotePlan"/>, or <see langword="null"/> when text is empty.</returns>
    public static ImportedQuotePlan? ParseQuoteObject(JsonElement quoteElement, int index, string sourcePrefix)
    {
        if (quoteElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? text = GetString(quoteElement, "text", "quote", "message");
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string author = GetString(quoteElement, "author", "originator", "user", "creator", "createdBy") ?? "Unknown";
        string? game = GetString(quoteElement, "game", "category", "gameCategory");
        int? number = GetInt32(quoteElement, "number", "quoteNumber", "_id", "id");
        DateTimeOffset? createdAt = GetTimestamp(quoteElement, "createdAt", "date", "timestamp");
        string keySuffix = number.HasValue
            ? number.Value.ToString(CultureInfo.InvariantCulture)
            : index.ToString(CultureInfo.InvariantCulture);

        return new ImportedQuotePlan(
            ItemKey: $"quote:{sourcePrefix}:{keySuffix}",
            Text: text.Trim(),
            AuthorDisplayName: string.IsNullOrWhiteSpace(author) ? "Unknown" : author.Trim(),
            GameCategory: string.IsNullOrWhiteSpace(game) ? null : game.Trim(),
            CreatedAtUtc: createdAt,
            OriginalQuoteNumber: number);
    }

    /// <summary>
    /// Parses counters from either a JSON array of counter objects or a JSON dictionary mapping counter names to counts.
    /// </summary>
    /// <param name="element">JSON array or object containing counters.</param>
    /// <param name="sourcePrefix">Source prefix for stable item keys.</param>
    /// <param name="destination">Destination list of counter plans.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Counter keys are canonically lowercase.")]
    public static void ParseCountersElement(
        JsonElement element,
        string sourcePrefix,
        List<ImportedCounterPlan> destination)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? name = GetString(item, "name", "counter", "id");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                long value = GetInt64(item, "value", "count", "amount") ?? 0L;
                string normalized = name.Trim();
                destination.Add(new ImportedCounterPlan(
                    ItemKey: $"counter:{sourcePrefix}:{normalized.ToLowerInvariant()}",
                    CounterName: normalized,
                    Value: value,
                    ScopeMode: CounterScopeMode.Global));
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in element.EnumerateObject())
            {
                string normalized = prop.Name.Trim();
                if (string.IsNullOrWhiteSpace(normalized))
                {
                    continue;
                }

                long value = 0L;
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt64(out long numeric))
                {
                    value = numeric;
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    normalized = GetString(prop.Value, "name") ?? normalized;
                    value = GetInt64(prop.Value, "value", "count", "amount") ?? 0L;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String
                    && long.TryParse(prop.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
                {
                    value = parsed;
                }

                destination.Add(new ImportedCounterPlan(
                    ItemKey: $"counter:{sourcePrefix}:{normalized.ToLowerInvariant()}",
                    CounterName: normalized,
                    Value: value,
                    ScopeMode: CounterScopeMode.Global));
            }
        }
    }

    /// <summary>
    /// Converts a duration specified in seconds or milliseconds to milliseconds.
    /// </summary>
    /// <param name="element">JSON object element.</param>
    /// <param name="msNames">Property names already expressed in milliseconds.</param>
    /// <param name="secondNames">Property names expressed in seconds.</param>
    /// <param name="defaultMs">Default duration in milliseconds when no matching property exists.</param>
    /// <returns>Non-negative delay duration in milliseconds.</returns>
    public static int ParseDelayMilliseconds(
        JsonElement element,
        string[] msNames,
        string[] secondNames,
        int defaultMs = 1000)
    {
        int? ms = GetInt32(element, msNames);
        if (ms.HasValue)
        {
            return Math.Max(0, ms.Value);
        }

        double? seconds = GetDouble(element, secondNames);
        return seconds.HasValue
            ? Math.Max(0, (int)Math.Round(seconds.Value * 1000d, MidpointRounding.AwayFromZero))
            : defaultMs;
    }

    /// <summary>
    /// Returns the first non-empty command/object array found under any of the specified property names.
    /// </summary>
    /// <param name="root">Root JSON object element.</param>
    /// <param name="names">Candidate property names checked in order.</param>
    /// <param name="value">Receives the matched JSON element.</param>
    /// <returns><see langword="true"/> if found; otherwise, <see langword="false"/>.</returns>
    public static bool TryGetAnyProperty(JsonElement root, out JsonElement value, params string[] names)
    {
        foreach (string name in names)
        {
            if (TryGetProperty(root, name, out value))
            {
                return true;
            }
        }

        value = default;
        return false;
    }
}
