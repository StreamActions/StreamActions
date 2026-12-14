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

using StreamActions.Core.Entities.Features;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Validates <see cref="ModerationFilterRule"/> definitions prior to persistence and compiles linear-time <see cref="RegexOptions.NonBacktracking"/> patterns.
/// </summary>
public static class FilterValidator
{
    /// <summary>
    /// Default regular expression options enforcing linear-time evaluation without backtracking.
    /// </summary>
    internal static RegexOptions NonBacktrackingOptions =>
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>
    /// Default match timeout in milliseconds applied to compiled moderation regular expressions.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All moderation regular expressions enforce <see cref="RegexOptions.NonBacktracking"/> for linear-time matching.
    /// A 5-second wall-clock bound preserves defense-in-depth timeout protection while avoiding spurious
    /// <see cref="RegexMatchTimeoutException"/> failures during cold JIT compilation, lazy DFA construction, or CPU contention.
    /// </para>
    /// </remarks>
    internal const int _defaultMatchTimeoutMilliseconds = 5_000;

    /// <summary>
    /// Default match timeout applied to compiled moderation regular expressions.
    /// </summary>
    internal static TimeSpan DefaultMatchTimeout { get; } = TimeSpan.FromMilliseconds(_defaultMatchTimeoutMilliseconds);

    /// <summary>
    /// Validates a <see cref="ModerationFilterRule"/> before save, rejecting empty patterns, negative minimum account ages, invalid regex syntax, and unsupported backtracking constructs.
    /// </summary>
    /// <param name="rule">The filter rule to validate.</param>
    /// <returns>A <see cref="FilterValidationResult"/> indicating whether the rule is valid.</returns>
    public static FilterValidationResult Validate(ModerationFilterRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        if (string.IsNullOrWhiteSpace(rule.Pattern))
        {
            return FilterValidationResult.Invalid("Filter pattern cannot be empty or whitespace.");
        }

        if (rule.MinAccountAgeDays is < 0)
        {
            return FilterValidationResult.Invalid("Minimum account age in days cannot be negative.");
        }

        if (rule.RuleType == ModerationFilterRuleType.Regex)
        {
            FilterValidationResult patternResult = ValidateRegexPattern(rule.Pattern, nameof(rule.Pattern));
            if (!patternResult.IsValid)
            {
                return patternResult;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.RequiredGamePattern))
        {
            FilterValidationResult requiredGameResult = ValidateRegexPattern(rule.RequiredGamePattern, nameof(rule.RequiredGamePattern));
            if (!requiredGameResult.IsValid)
            {
                return requiredGameResult;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.RequiredTitlePattern))
        {
            FilterValidationResult requiredTitleResult = ValidateRegexPattern(rule.RequiredTitlePattern, nameof(rule.RequiredTitlePattern));
            if (!requiredTitleResult.IsValid)
            {
                return requiredTitleResult;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.ExemptGamePattern))
        {
            FilterValidationResult exemptGameResult = ValidateRegexPattern(rule.ExemptGamePattern, nameof(rule.ExemptGamePattern));
            if (!exemptGameResult.IsValid)
            {
                return exemptGameResult;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.ExemptTitlePattern))
        {
            FilterValidationResult exemptTitleResult = ValidateRegexPattern(rule.ExemptTitlePattern, nameof(rule.ExemptTitlePattern));
            if (!exemptTitleResult.IsValid)
            {
                return exemptTitleResult;
            }
        }

        return FilterValidationResult.Valid();
    }

    /// <summary>
    /// Validates that a regular expression pattern compiles cleanly under <see cref="RegexOptions.NonBacktracking"/>.
    /// </summary>
    /// <param name="pattern">The regular expression pattern string.</param>
    /// <param name="fieldName">The rule field name included in validation errors.</param>
    /// <returns>A <see cref="FilterValidationResult"/> indicating whether <paramref name="pattern"/> is valid.</returns>
    public static FilterValidationResult ValidateRegexPattern(string? pattern, string fieldName = "Pattern")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);

        if (string.IsNullOrWhiteSpace(pattern))
        {
            return FilterValidationResult.Invalid($"{fieldName} cannot be empty or whitespace.");
        }

        try
        {
            _ = CompileNonBacktrackingRegex(pattern);
            return FilterValidationResult.Valid();
        }
        catch (RegexParseException ex)
        {
            return FilterValidationResult.Invalid($"Invalid regular expression syntax in {fieldName}: {ex.Message}");
        }
        catch (NotSupportedException ex)
        {
            return FilterValidationResult.Invalid($"Unsupported backtracking construct in {fieldName}: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            return FilterValidationResult.Invalid($"Invalid regular expression in {fieldName}: {ex.Message}");
        }
    }

    /// <summary>
    /// Compiles a regular expression pattern using <see cref="RegexOptions.NonBacktracking"/>, <see cref="RegexOptions.IgnoreCase"/>, and <see cref="RegexOptions.CultureInvariant"/>.
    /// </summary>
    /// <param name="pattern">The regular expression pattern to compile.</param>
    /// <returns>A compiled <see cref="Regex"/> instance.</returns>
    internal static Regex CompileNonBacktrackingRegex(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        return new(pattern, NonBacktrackingOptions, DefaultMatchTimeout);
    }
}
