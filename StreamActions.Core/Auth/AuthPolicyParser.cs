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

using StreamActions.Core.Entities.Configuration;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Core.Auth;

/// <summary>
/// Parses persisted authentication policy strings into strongly typed policy enums.
/// </summary>
public static class AuthPolicyParser
{
    /// <summary>
    /// Seeded legacy string value representing the default instance-only policy.
    /// </summary>
    public const string InstanceDefaultValue = "instance_default";

    /// <summary>
    /// Default display name and TOTP issuer used when <see cref="InstanceSettings"/> values are blank.
    /// </summary>
    public const string DefaultInstanceName = "StreamActions";

    /// <summary>
    /// Resolves the effective display name for the instance, falling back to <see cref="DefaultInstanceName"/> when blank.
    /// </summary>
    /// <param name="settings">The instance settings, or <see langword="null"/>.</param>
    /// <returns>The trimmed instance name or <see cref="DefaultInstanceName"/>.</returns>
    public static string ResolveInstanceName(InstanceSettings? settings) =>
        string.IsNullOrWhiteSpace(settings?.InstanceName)
            ? DefaultInstanceName
            : settings.InstanceName.Trim();

    /// <summary>
    /// Resolves the effective TOTP issuer label for <c>otpauth://</c> provisioning URIs, falling back to <see cref="DefaultInstanceName"/> when blank.
    /// </summary>
    /// <param name="settings">The instance settings, or <see langword="null"/>.</param>
    /// <returns>The trimmed TOTP issuer name or <see cref="DefaultInstanceName"/>.</returns>
    public static string ResolveTotpIssuerName(InstanceSettings? settings) =>
        string.IsNullOrWhiteSpace(settings?.TotpIssuerName)
            ? DefaultInstanceName
            : settings.TotpIssuerName.Trim();

    /// <summary>
    /// Formats a browser page title using the optional <paramref name="pageName"/> and <paramref name="instanceName"/>, always ending with <see cref="DefaultInstanceName"/> without duplicating it.
    /// </summary>
    /// <param name="pageName">The page-specific title segment, or <see langword="null"/>/whitespace for the home page.</param>
    /// <param name="instanceName">The configured instance display name, or <see langword="null"/>/whitespace when unset.</param>
    /// <returns>The formatted browser page title.</returns>
    public static string FormatPageTitle(string? pageName, string? instanceName)
    {
        string? trimmedPageName = string.IsNullOrWhiteSpace(pageName) ? null : pageName.Trim();
        string? trimmedInstanceName = string.IsNullOrWhiteSpace(instanceName) ? null : instanceName.Trim();
        bool hasCustomInstanceName = trimmedInstanceName is not null &&
            !string.Equals(trimmedInstanceName, DefaultInstanceName, StringComparison.OrdinalIgnoreCase);

        return trimmedPageName is not null
            ? hasCustomInstanceName
                ? $"{trimmedPageName} - {trimmedInstanceName} - {DefaultInstanceName}"
                : $"{trimmedPageName} - {DefaultInstanceName}"
            : hasCustomInstanceName
            ? $"{trimmedInstanceName} - {DefaultInstanceName}"
            : DefaultInstanceName;
    }

    /// <summary>
    /// Formats a browser page title using the optional <paramref name="pageName"/> and the configured instance name in <paramref name="settings"/>.
    /// </summary>
    /// <param name="pageName">The page-specific title segment, or <see langword="null"/>/whitespace for the home page.</param>
    /// <param name="settings">The instance settings, or <see langword="null"/>.</param>
    /// <returns>The formatted browser page title.</returns>
    public static string FormatPageTitle(string? pageName, InstanceSettings? settings) =>
        FormatPageTitle(pageName, settings?.InstanceName);

    /// <summary>
    /// Parses a persisted OAuth application policy string into an <see cref="InstanceOAuthAppPolicy"/> value.
    /// </summary>
    /// <param name="value">The persisted policy string.</param>
    /// <returns>The parsed <see cref="InstanceOAuthAppPolicy"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is non-empty and does not map to a valid <see cref="InstanceOAuthAppPolicy"/>.</exception>
    public static InstanceOAuthAppPolicy ParseOAuthAppPolicy(string? value) =>
        TryParseOAuthAppPolicy(value, out InstanceOAuthAppPolicy policy)
            ? policy
            : throw new ArgumentException($"Unknown OAuth application policy '{value}'.", nameof(value));

    /// <summary>
    /// Attempts to parse a persisted OAuth application policy string into an <see cref="InstanceOAuthAppPolicy"/> value.
    /// </summary>
    /// <param name="value">The persisted policy string.</param>
    /// <param name="policy">When this method returns <see langword="true"/>, contains the parsed <see cref="InstanceOAuthAppPolicy"/>.</param>
    /// <returns><see langword="true"/> if the string was null, whitespace, or mapped to a valid policy; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseOAuthAppPolicy(string? value, out InstanceOAuthAppPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            policy = InstanceOAuthAppPolicy.InstanceOnly;
            return true;
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, InstanceDefaultValue, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "instance_only", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceOAuthAppPolicy.InstanceOnly;
            return true;
        }

        if (string.Equals(trimmed, "instance_with_optional_override", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceOAuthAppPolicy.InstanceWithOptionalOverride;
            return true;
        }

        if (string.Equals(trimmed, "instance_login_with_streamer_api_oauth", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceOAuthAppPolicy.InstanceLoginWithStreamerApiOAuth;
            return true;
        }

        if (string.Equals(trimmed, "require_streamer_oauth_app", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceOAuthAppPolicy.RequireStreamerOAuthApp;
            return true;
        }

        if (Enum.TryParse(trimmed, ignoreCase: true, out InstanceOAuthAppPolicy parsed) && Enum.IsDefined(parsed))
        {
            policy = parsed;
            return true;
        }

        policy = InstanceOAuthAppPolicy.InstanceOnly;
        return false;
    }

    /// <summary>
    /// Reads all valid per-platform <see cref="InstanceOAuthAppPolicy"/> overrides from <see cref="InstanceSettings.PlatformOAuthAppPoliciesJson"/>.
    /// </summary>
    /// <param name="settings">The instance settings.</param>
    /// <returns>A case-insensitive dictionary mapping normalized platform identifiers to their overridden policies.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public static IReadOnlyDictionary<string, InstanceOAuthAppPolicy> GetPlatformOAuthAppPolicies(InstanceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Dictionary<string, InstanceOAuthAppPolicy> result = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(settings.PlatformOAuthAppPoliciesJson))
        {
            return result;
        }

        Dictionary<string, string>? raw;
        try
        {
            raw = JsonSerializer.Deserialize<Dictionary<string, string>>(settings.PlatformOAuthAppPoliciesJson);
        }
        catch (JsonException)
        {
            return result;
        }

        if (raw is null)
        {
            return result;
        }

        foreach (KeyValuePair<string, string> entry in raw)
        {
            if (string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value))
            {
                continue;
            }

            if (TryParseOAuthAppPolicy(entry.Value, out InstanceOAuthAppPolicy parsed))
            {
                result[entry.Key.Trim().ToLowerInvariant()] = parsed;
            }
        }

        return result;
    }

    /// <summary>
    /// Attempts to retrieve an explicit per-platform <see cref="InstanceOAuthAppPolicy"/> override from <paramref name="settings"/>.
    /// </summary>
    /// <param name="settings">The instance settings.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="policy">When this method returns <see langword="true"/>, contains the explicit platform policy override.</param>
    /// <returns><see langword="true"/> if an explicit override exists for <paramref name="platformId"/>; otherwise, <see langword="false"/>.</returns>
    public static bool TryGetPlatformOAuthAppPolicyOverride(
        InstanceSettings settings,
        string platformId,
        out InstanceOAuthAppPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        IReadOnlyDictionary<string, InstanceOAuthAppPolicy> overrides = GetPlatformOAuthAppPolicies(settings);
        return overrides.TryGetValue(platformId.Trim(), out policy);
    }

    /// <summary>
    /// Resolves the effective <see cref="InstanceOAuthAppPolicy"/> for a specific platform, falling back to <see cref="InstanceSettings.InstanceOAuthAppPolicy"/> when no override exists.
    /// </summary>
    /// <param name="settings">The instance settings.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <returns>The effective <see cref="InstanceOAuthAppPolicy"/> for <paramref name="platformId"/>.</returns>
    public static InstanceOAuthAppPolicy ResolveOAuthAppPolicy(InstanceSettings settings, string platformId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        return TryGetPlatformOAuthAppPolicyOverride(settings, platformId, out InstanceOAuthAppPolicy overridePolicy)
            ? overridePolicy
            : ParseOAuthAppPolicy(settings.InstanceOAuthAppPolicy);
    }

    /// <summary>
    /// Sets or clears a per-platform <see cref="InstanceOAuthAppPolicy"/> override in <see cref="InstanceSettings.PlatformOAuthAppPoliciesJson"/>.
    /// </summary>
    /// <param name="settings">The instance settings to update.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="policy">The override policy to store, or <see langword="null"/> to remove the override and fall back to the instance default.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public static void SetPlatformOAuthAppPolicy(
        InstanceSettings settings,
        string platformId,
        InstanceOAuthAppPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        IReadOnlyDictionary<string, InstanceOAuthAppPolicy> existing = GetPlatformOAuthAppPolicies(settings);
        Dictionary<string, string> updated = new(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, InstanceOAuthAppPolicy> entry in existing)
        {
            updated[entry.Key] = entry.Value.ToString();
        }

        if (policy.HasValue)
        {
            updated[normalizedPlatformId] = policy.Value.ToString();
        }
        else
        {
            _ = updated.Remove(normalizedPlatformId);
        }

        settings.PlatformOAuthAppPoliciesJson = updated.Count == 0
            ? null
            : JsonSerializer.Serialize(updated);
    }

    /// <summary>
    /// Parses a persisted bot account policy string into an <see cref="InstanceBotAccountPolicy"/> value.
    /// </summary>
    /// <param name="value">The persisted policy string.</param>
    /// <returns>The parsed <see cref="InstanceBotAccountPolicy"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is non-empty and does not map to a valid <see cref="InstanceBotAccountPolicy"/>.</exception>
    public static InstanceBotAccountPolicy ParseBotAccountPolicy(string? value) =>
        TryParseBotAccountPolicy(value, out InstanceBotAccountPolicy policy)
            ? policy
            : throw new ArgumentException($"Unknown bot account policy '{value}'.", nameof(value));

    /// <summary>
    /// Attempts to parse a persisted bot account policy string into an <see cref="InstanceBotAccountPolicy"/> value.
    /// </summary>
    /// <param name="value">The persisted policy string.</param>
    /// <param name="policy">When this method returns <see langword="true"/>, contains the parsed <see cref="InstanceBotAccountPolicy"/>.</param>
    /// <returns><see langword="true"/> if the string was null, whitespace, or mapped to a valid policy; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseBotAccountPolicy(string? value, out InstanceBotAccountPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            policy = InstanceBotAccountPolicy.DefaultOnly;
            return true;
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, InstanceDefaultValue, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "default_only", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceBotAccountPolicy.DefaultOnly;
            return true;
        }

        if (string.Equals(trimmed, "default_with_optional_override", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceBotAccountPolicy.DefaultWithOptionalOverride;
            return true;
        }

        if (string.Equals(trimmed, "require_streamer_bot_account", StringComparison.OrdinalIgnoreCase))
        {
            policy = InstanceBotAccountPolicy.RequireStreamerBotAccount;
            return true;
        }

        if (Enum.TryParse(trimmed, ignoreCase: true, out InstanceBotAccountPolicy parsed) && Enum.IsDefined(parsed))
        {
            policy = parsed;
            return true;
        }

        policy = InstanceBotAccountPolicy.DefaultOnly;
        return false;
    }
}
