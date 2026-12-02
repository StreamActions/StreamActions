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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Categorizes automated chat moderation filters and per-category strike tracking buckets.
/// </summary>
public enum ModerationFilterCategory
{
    /// <summary>
    /// Unauthorized links, domains, or obfuscated URLs.
    /// </summary>
    Links = 0,

    /// <summary>
    /// Workspace-configured banned words or phrases.
    /// </summary>
    BannedPhrases = 1,

    /// <summary>
    /// Subscribed external or instance-wide community blocklist entries.
    /// </summary>
    Blocklist = 2,

    /// <summary>
    /// Rules scoped by stream title or active game/category context.
    /// </summary>
    TitleGameContext = 3,

    /// <summary>
    /// Rules targeting first-time chatters or newly created accounts.
    /// </summary>
    FirstTimeChatter = 4,

    /// <summary>
    /// Excessive uppercase or symbol spam filters.
    /// </summary>
    CapsOrSymbols = 5,

    /// <summary>
    /// Custom regular expression filters.
    /// </summary>
    Regex = 6,

    /// <summary>
    /// Rules targeting platform-flagged suspicious users.
    /// </summary>
    SuspiciousUser = 7,

    /// <summary>
    /// Emergency lockdown or burst-shield enforcement.
    /// </summary>
    Lockdown = 8,
}

/// <summary>
/// Identifies the pattern evaluation mode for a moderation filter rule.
/// </summary>
public enum ModerationFilterRuleType
{
    /// <summary>
    /// Substring or word-boundary phrase match against normalized message text.
    /// </summary>
    Phrase = 0,

    /// <summary>
    /// Regular expression match evaluated with timeout protection.
    /// </summary>
    Regex = 1,

    /// <summary>
    /// Domain or URL pattern match.
    /// </summary>
    Link = 2,

    /// <summary>
    /// Rule conditioned on stream title or game/category context.
    /// </summary>
    TitleGameContext = 3,

    /// <summary>
    /// Rule conditioned on first-time chatter status or account age.
    /// </summary>
    FirstTimeChatter = 4,

    /// <summary>
    /// Rule conditioned on platform suspicious-user indicators.
    /// </summary>
    SuspiciousUser = 5,
}

/// <summary>
/// Controls whether a moderation punishment policy applies a fixed action or escalates across repeated offenses.
/// </summary>
public enum PunishmentMode
{
    /// <summary>
    /// Always applies the configured static punishment step without accumulating user strikes.
    /// </summary>
    Static = 0,

    /// <summary>
    /// Increments per-category strikes within the decay window and selects the corresponding escalation step.
    /// </summary>
    Escalating = 1,
}

/// <summary>
/// Specifies the enforcement action recommended or executed for a moderation match.
/// </summary>
public enum ModerationActionType
{
    /// <summary>
    /// Takes no moderation action.
    /// </summary>
    None = 0,

    /// <summary>
    /// Delivers a warning to the user without deleting the message or timing out the user.
    /// </summary>
    WarnOnly = 1,

    /// <summary>
    /// Deletes the offending message silently without issuing a warning.
    /// </summary>
    DeleteOnly = 2,

    /// <summary>
    /// Deletes the offending message and delivers a warning to the user.
    /// </summary>
    DeleteAndWarn = 3,

    /// <summary>
    /// Temporarily times out the offending user for the configured duration.
    /// </summary>
    Timeout = 4,

    /// <summary>
    /// Permanently bans the offending user from the channel.
    /// </summary>
    PermanentBan = 5,
}

/// <summary>
/// Controls how moderation warnings are delivered to a user.
/// </summary>
public enum WarningDeliveryMode
{
    /// <summary>
    /// Attempts a platform-native moderation warning first and falls back to an outbound chat reply if unsupported or unsuccessful.
    /// </summary>
    PlatformNativeWarningWithChatFallback = 0,

    /// <summary>
    /// Always sends warnings via the outbound chat dispatcher without invoking platform-native warning APIs.
    /// </summary>
    ChatMessageOnly = 1,

    /// <summary>
    /// Uses platform-native warnings exclusively and suppresses chat fallback if unsupported or unsuccessful.
    /// </summary>
    PlatformNativeWarningOnly = 2,

    /// <summary>
    /// Suppresses all warning delivery while still executing message deletion, timeout, or ban actions.
    /// </summary>
    Silent = 3,
}

/// <summary>
/// Defines the chat restriction policy applied while workspace emergency lockdown mode is active.
/// </summary>
public enum LockdownPolicy
{
    /// <summary>
    /// Restricts chat participation to followers only.
    /// </summary>
    FollowerOnly = 0,

    /// <summary>
    /// Restricts chat participation to subscribers only.
    /// </summary>
    SubscriberOnly = 1,

    /// <summary>
    /// Restricts chat participation to VIPs, moderators, and broadcasters.
    /// </summary>
    VipOrHigherOnly = 2,

    /// <summary>
    /// Deletes messages from all non-exempt users without timing them out.
    /// </summary>
    DeleteAllNonExempt = 3,

    /// <summary>
    /// Times out all non-exempt users who post during lockdown.
    /// </summary>
    TimeoutAllNonExempt = 4,
}

/// <summary>
/// Controls how aggressively the built-in link filter detects URLs, scheme-less domains, and anti-workaround obfuscations.
/// </summary>
public enum LinkFilterMode
{
    /// <summary>
    /// Matches explicit URLs (<c>http://</c>, <c>https://</c>, <c>ftp://</c>, <c>www.</c>) and <c>[word].[word]</c> patterns without IANA TLD list lookup or anti-workaround obfuscation detection.
    /// </summary>
    Basic = 0,

    /// <summary>
    /// Matches explicit URLs and scheme-less IANA TLDs without anti-workaround obfuscated dots or leetspeak/spaced TLD detection.
    /// </summary>
    Moderate = 1,

    /// <summary>
    /// Matches explicit URLs, scheme-less IANA TLDs, and anti-workaround obfuscated dots (<c>[.]</c>, <c>(dot)</c>, <c> . </c>) and leetspeak or spaced TLD variants (<c>c0m</c>, <c>n3t</c>, <c>c o m</c>, <c>1nf0</c>).
    /// </summary>
    Strict = 2,
}

/// <summary>
/// Describes a single enforcement step within a static or escalating <see cref="ModerationPunishmentPolicy"/>.
/// </summary>
public sealed record ModerationPunishmentStep
{
    /// <summary>
    /// Gets the moderation action to apply for this step.
    /// </summary>
    public ModerationActionType ActionType { get; init; } = ModerationActionType.DeleteAndWarn;

    /// <summary>
    /// Gets the timeout duration in seconds when <see cref="ActionType"/> is <see cref="ModerationActionType.Timeout"/>.
    /// </summary>
    public int? DurationSeconds { get; init; }

    /// <summary>
    /// Gets a value indicating whether a warning message should be delivered for this step.
    /// </summary>
    public bool SendWarning { get; init; } = true;

    /// <summary>
    /// Gets an optional custom warning message template for this step.
    /// </summary>
    public string? WarningTemplate { get; init; }

    /// <summary>
    /// Gets an optional warning delivery mode overriding both the policy and workspace defaults.
    /// </summary>
    public WarningDeliveryMode? WarningDeliveryModeOverride { get; init; }
}

/// <summary>
/// Configures static or strike-escalating moderation enforcement for a filter category or rule override.
/// </summary>
public sealed record ModerationPunishmentPolicy
{
    /// <summary>
    /// Cached JSON serializer options used for persisting and loading moderation punishment policies.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Gets the punishment evaluation mode (<see cref="PunishmentMode.Static"/> or <see cref="PunishmentMode.Escalating"/>).
    /// </summary>
    public PunishmentMode Mode { get; init; } = PunishmentMode.Static;

    /// <summary>
    /// Gets the duration in seconds after a user's last offense before accumulated strikes decay back to zero.
    /// </summary>
    public int StrikeDecayWindowSeconds { get; init; } = 86400;

    /// <summary>
    /// Gets an optional warning delivery mode overriding the workspace default for all steps in this policy.
    /// </summary>
    public WarningDeliveryMode? WarningDeliveryMode { get; init; }

    /// <summary>
    /// Gets the punishment step used when <see cref="Mode"/> is <see cref="PunishmentMode.Static"/> or as a fallback when no escalation steps are configured.
    /// </summary>
    public ModerationPunishmentStep StaticStep { get; init; } = new()
    {
        ActionType = ModerationActionType.DeleteAndWarn,
        SendWarning = true,
    };

    /// <summary>
    /// Gets the ordered strike ladder used when <see cref="Mode"/> is <see cref="PunishmentMode.Escalating"/>.
    /// </summary>
    public IReadOnlyList<ModerationPunishmentStep> EscalationSteps { get; init; } = [];

    /// <summary>
    /// Creates the default static moderation punishment policy (<see cref="ModerationActionType.DeleteAndWarn"/>).
    /// </summary>
    /// <returns>A default <see cref="ModerationPunishmentPolicy"/> instance.</returns>
    public static ModerationPunishmentPolicy CreateDefault() => new();

    /// <summary>
    /// Creates a static <see cref="ModerationPunishmentPolicy"/> with a single non-escalating punishment step.
    /// </summary>
    /// <param name="actionType">The moderation action to apply.</param>
    /// <param name="durationSeconds">Optional timeout duration in seconds for <see cref="ModerationActionType.Timeout"/>.</param>
    /// <param name="sendWarning">Whether a warning should be sent.</param>
    /// <param name="warningTemplate">Optional custom warning message template.</param>
    /// <param name="warningDeliveryMode">Optional policy-level warning delivery mode override.</param>
    /// <returns>A configured static <see cref="ModerationPunishmentPolicy"/>.</returns>
    public static ModerationPunishmentPolicy CreateStatic(
        ModerationActionType actionType = ModerationActionType.DeleteAndWarn,
        int? durationSeconds = null,
        bool sendWarning = true,
        string? warningTemplate = null,
        WarningDeliveryMode? warningDeliveryMode = null) =>
        new()
        {
            Mode = PunishmentMode.Static,
            WarningDeliveryMode = warningDeliveryMode,
            StaticStep = new()
            {
                ActionType = actionType,
                DurationSeconds = durationSeconds,
                SendWarning = sendWarning,
                WarningTemplate = warningTemplate,
            },
        };

    /// <summary>
    /// Creates an escalating <see cref="ModerationPunishmentPolicy"/> with a strike ladder and decay window.
    /// </summary>
    /// <param name="escalationSteps">The ordered strike steps.</param>
    /// <param name="strikeDecayWindowSeconds">The strike decay window in seconds (defaults to 86400).</param>
    /// <param name="warningDeliveryMode">Optional policy-level warning delivery mode override.</param>
    /// <returns>A configured escalating <see cref="ModerationPunishmentPolicy"/>.</returns>
    public static ModerationPunishmentPolicy CreateEscalating(
        IReadOnlyList<ModerationPunishmentStep> escalationSteps,
        int strikeDecayWindowSeconds = 86400,
        WarningDeliveryMode? warningDeliveryMode = null)
    {
        ArgumentNullException.ThrowIfNull(escalationSteps);

        return new()
        {
            Mode = PunishmentMode.Escalating,
            StrikeDecayWindowSeconds = strikeDecayWindowSeconds,
            WarningDeliveryMode = warningDeliveryMode,
            StaticStep = escalationSteps.Count > 0 ? escalationSteps[0] : new(),
            EscalationSteps = [.. escalationSteps],
        };
    }

    /// <summary>
    /// Serializes this policy to JSON using cached serialization options.
    /// </summary>
    /// <returns>The serialized JSON string.</returns>
    public string ToJson() => JsonSerializer.Serialize(this, _jsonOptions);

    /// <summary>
    /// Deserializes a <see cref="ModerationPunishmentPolicy"/> from JSON, returning <see langword="null"/> when <paramref name="json"/> is blank.
    /// </summary>
    /// <param name="json">The serialized JSON string, or <see langword="null"/>.</param>
    /// <returns>The deserialized policy, or <see langword="null"/> if <paramref name="json"/> is null or whitespace.</returns>
    public static ModerationPunishmentPolicy? FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<ModerationPunishmentPolicy>(json, _jsonOptions);

    /// <summary>
    /// Deserializes a <see cref="ModerationPunishmentPolicy"/> from JSON, falling back to <see cref="CreateDefault"/> when blank or malformed.
    /// </summary>
    /// <param name="json">The serialized JSON string, or <see langword="null"/>.</param>
    /// <returns>The deserialized policy, or a default policy if <paramref name="json"/> is null, whitespace, or invalid JSON.</returns>
    public static ModerationPunishmentPolicy FromJsonOrDefault(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return CreateDefault();
        }

        try
        {
            return JsonSerializer.Deserialize<ModerationPunishmentPolicy>(json, _jsonOptions) ?? CreateDefault();
        }
        catch (JsonException)
        {
            return CreateDefault();
        }
    }

    /// <summary>
    /// Serializes a map of per-category moderation punishment policies to JSON.
    /// </summary>
    /// <param name="policies">The category policy map to serialize.</param>
    /// <returns>A JSON object mapping <see cref="ModerationFilterCategory"/> names to policies.</returns>
    public static string SerializeCategoryPolicies(IReadOnlyDictionary<ModerationFilterCategory, ModerationPunishmentPolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);
        return JsonSerializer.Serialize(policies, _jsonOptions);
    }

    /// <summary>
    /// Deserializes a map of per-category moderation punishment policies from JSON.
    /// </summary>
    /// <param name="json">The serialized JSON string, or <see langword="null"/>.</param>
    /// <returns>A dictionary of category policies, or an empty dictionary when <paramref name="json"/> is blank or invalid.</returns>
    public static Dictionary<ModerationFilterCategory, ModerationPunishmentPolicy> DeserializeCategoryPolicies(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<ModerationFilterCategory, ModerationPunishmentPolicy>>(json, _jsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// Represents the outcome of evaluating an inbound chat message through the moderation pipeline.
/// </summary>
public sealed record ModerationResult
{
    /// <summary>
    /// Gets a value indicating whether the message is allowed to proceed through chat and command processing.
    /// </summary>
    public bool IsAllowed { get; init; }

    /// <summary>
    /// Gets the identifier of the matched moderation filter rule, if any.
    /// </summary>
    public Guid? MatchedRuleId { get; init; }

    /// <summary>
    /// Gets the name of the matched moderation filter rule, if any.
    /// </summary>
    public string? MatchedRuleName { get; init; }

    /// <summary>
    /// Gets the moderation filter category that triggered the match, if any.
    /// </summary>
    public ModerationFilterCategory? FilterCategory { get; init; }

    /// <summary>
    /// Gets the enforcement action recommended by policy evaluation.
    /// </summary>
    public ModerationActionType RecommendedAction { get; init; }

    /// <summary>
    /// Gets the timeout duration in seconds when <see cref="RecommendedAction"/> is <see cref="ModerationActionType.Timeout"/>.
    /// </summary>
    public int? TimeoutDurationSeconds { get; init; }

    /// <summary>
    /// Gets the resolved warning delivery mode for this outcome.
    /// </summary>
    public WarningDeliveryMode WarningDeliveryMode { get; init; }

    /// <summary>
    /// Gets a value indicating whether a warning should be sent to the user.
    /// </summary>
    public bool SendWarning { get; init; }

    /// <summary>
    /// Gets the formatted warning message to deliver, if any.
    /// </summary>
    public string? WarningMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether an active user permit was consumed to allow this message.
    /// </summary>
    public bool PermitConsumed { get; init; }

    /// <summary>
    /// Gets the user's current strike count in <see cref="FilterCategory"/> after evaluation.
    /// </summary>
    public int CurrentStrikeCount { get; init; }

    /// <summary>
    /// Gets the original raw message text prior to Unicode homoglyph normalization.
    /// </summary>
    public string RawText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the Unicode-normalized message text evaluated by moderation filters.
    /// </summary>
    public string NormalizedText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the specific normalized substring or token that triggered the match, if any.
    /// </summary>
    public string? MatchedText { get; init; }

    /// <summary>
    /// Gets a human-readable explanation for why the message was flagged or allowed.
    /// </summary>
    public string? Reason { get; init; }
}

/// <summary>
/// Represents the dry-run result of simulating moderation rules against sample text without recording strikes, consuming permits, or executing actions.
/// </summary>
public sealed record ModerationSimulationResult
{
    /// <summary>
    /// Gets a value indicating whether the simulated message would be allowed.
    /// </summary>
    public bool IsAllowed { get; init; }

    /// <summary>
    /// Gets the original raw input text.
    /// </summary>
    public string RawText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the Unicode-normalized input text.
    /// </summary>
    public string NormalizedText { get; init; } = string.Empty;

    /// <summary>
    /// Gets the identifier of the matched moderation filter rule, if any.
    /// </summary>
    public Guid? MatchedRuleId { get; init; }

    /// <summary>
    /// Gets the name of the matched moderation filter rule, if any.
    /// </summary>
    public string? MatchedRuleName { get; init; }

    /// <summary>
    /// Gets the moderation filter category that would trigger, if any.
    /// </summary>
    public ModerationFilterCategory? FilterCategory { get; init; }

    /// <summary>
    /// Gets the matched substring or token, if any.
    /// </summary>
    public string? MatchedText { get; init; }

    /// <summary>
    /// Gets the enforcement action that would be applied.
    /// </summary>
    public ModerationActionType WouldApplyAction { get; init; }

    /// <summary>
    /// Gets the timeout duration in seconds that would be applied when <see cref="WouldApplyAction"/> is <see cref="ModerationActionType.Timeout"/>.
    /// </summary>
    public int? WouldApplyDurationSeconds { get; init; }

    /// <summary>
    /// Gets the warning delivery mode that would be used.
    /// </summary>
    public WarningDeliveryMode WouldDeliveryMode { get; init; }

    /// <summary>
    /// Gets a human-readable explanation of the simulation result.
    /// </summary>
    public string? Reason { get; init; }
}

/// <summary>
/// Represents the outcome of screening an overlay alert payload (such as a resub message, cheer message, or TTS text) against moderation filters.
/// </summary>
public sealed record AlertPayloadModerationResult
{
    /// <summary>
    /// Gets a value indicating whether the alert payload is safe to render on stream overlays.
    /// </summary>
    public bool IsAllowed { get; init; }

    /// <summary>
    /// Gets the identifier of the matched moderation filter rule, if any.
    /// </summary>
    public Guid? MatchedRuleId { get; init; }

    /// <summary>
    /// Gets the name of the matched moderation filter rule, if any.
    /// </summary>
    public string? MatchedRuleName { get; init; }

    /// <summary>
    /// Gets the moderation filter category that blocked the alert payload, if any.
    /// </summary>
    public ModerationFilterCategory? FilterCategory { get; init; }

    /// <summary>
    /// Gets a human-readable explanation of why the alert payload was blocked, if any.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets the normalized text fragment that matched, if any.
    /// </summary>
    public string? NormalizedMatchedText { get; init; }

    /// <summary>
    /// Gets the payload field name in which the match occurred (for example, <c>message</c> or <c>username</c>), if any.
    /// </summary>
    public string? MatchedField { get; init; }
}

/// <summary>
/// Represents the validation result for a moderation filter pattern or regular expression before saving.
/// </summary>
public sealed record FilterValidationResult
{
    /// <summary>
    /// Gets a value indicating whether the filter rule pattern is syntactically valid and safe to evaluate.
    /// </summary>
    public bool IsValid { get; init; }

    /// <summary>
    /// Gets a descriptive validation error message when <see cref="IsValid"/> is <see langword="false"/>.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Creates a successful <see cref="FilterValidationResult"/>.
    /// </summary>
    /// <returns>A valid <see cref="FilterValidationResult"/> instance.</returns>
    public static FilterValidationResult Valid() => new() { IsValid = true };

    /// <summary>
    /// Creates a failed <see cref="FilterValidationResult"/> with the specified validation error message.
    /// </summary>
    /// <param name="errorMessage">A descriptive validation error message.</param>
    /// <returns>An invalid <see cref="FilterValidationResult"/> instance.</returns>
    public static FilterValidationResult Invalid(string errorMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new()
        {
            IsValid = false,
            ErrorMessage = errorMessage,
        };
    }
}
