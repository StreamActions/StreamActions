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

using StreamActions.Abstractions.Actions;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Users;
using StreamActions.Twitch.UI.Abstractions;
using System.Globalization;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Shared session-lease, parameter-parsing, user-resolution, and Helix response helpers for Twitch Action Blocks.
/// </summary>
internal static class TwitchActionHelpers
{
    #region Internal Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch action handlers.
    /// </summary>
    internal const string _twitchPlatformId = "twitch";

    #endregion Internal Constants

    #region Private Fields

    /// <summary>
    /// Delimiters accepted for comma/semicolon-separated parameter lists.
    /// </summary>
    private static readonly char[] _commaSemicolonSeparators = [',', ';'];

    /// <summary>
    /// Delimiters accepted for comma/semicolon/newline-separated parameter lists.
    /// </summary>
    private static readonly char[] _commaSemicolonNewlineSeparators = [',', ';', '\r', '\n'];

    #endregion Private Fields

    #region Internal Methods

    /// <summary>
    /// Acquires the workspace's <see cref="TwitchWorkspaceSessionLease"/> from the scoped service provider.
    /// </summary>
    /// <param name="context">The active action execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The acquired <see cref="TwitchWorkspaceSessionLease"/>, or <see langword="null"/> if unavailable.</returns>
    internal static async ValueTask<TwitchWorkspaceSessionLease?> AcquireLeaseAsync(
        IActionExecutionContext context,
        CancellationToken cancellationToken) =>
        context.ServiceProvider?.GetService(typeof(ITwitchWorkspaceSessionProvider)) is not ITwitchWorkspaceSessionProvider provider
            ? null
            : await provider.GetSessionAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Executes <paramref name="operation"/> inside a guaranteed <c>await using</c> <see cref="TwitchWorkspaceSessionLease"/> scope.
    /// </summary>
    /// <param name="context">The active action execution context.</param>
    /// <param name="operation">The asynchronous action callback receiving the acquired lease.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The action's optional string output, or <see langword="null"/> when no valid session lease is available.</returns>
    internal static async ValueTask<string?> ExecuteWithLeaseAsync(
        IActionExecutionContext context,
        Func<TwitchWorkspaceSessionLease, ValueTask<string?>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(operation);

        TwitchWorkspaceSessionLease? lease = await AcquireLeaseAsync(context, cancellationToken).ConfigureAwait(false);
        if (lease is null || string.IsNullOrWhiteSpace(lease.BroadcasterId))
        {
            if (lease is not null)
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }

            return null;
        }

        await using (lease.ConfigureAwait(false))
        {
            return await operation(lease).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ensures a Helix API response succeeded without exposing sensitive credentials in the error message.
    /// </summary>
    /// <typeparam name="TResponse">The response type deriving from <see cref="JsonApiResponse"/>.</typeparam>
    /// <param name="response">The Helix response instance.</param>
    /// <param name="operationName">A descriptive operation name for diagnostics.</param>
    /// <returns>The validated <typeparamref name="TResponse"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="response"/> is <see langword="null"/> or has a non-success HTTP status code.</exception>
    internal static TResponse EnsureSuccess<TResponse>(TResponse? response, string operationName)
        where TResponse : JsonApiResponse
    {
        if (response is null)
        {
            throw new InvalidOperationException($"Twitch Helix request '{operationName}' returned an empty response.");
        }

        if (!response.IsSuccessStatusCode)
        {
            string detail = string.IsNullOrWhiteSpace(response.Message) ? response.Error : response.Message;
            throw new InvalidOperationException(
                $"Twitch Helix request '{operationName}' failed with status {(int)response.Status} ({response.Status}): {detail}");
        }

        return response;
    }

    /// <summary>
    /// Resolves a Twitch user identifier from either a numeric user ID or a login name via Helix <see cref="User.GetUsers"/>.
    /// </summary>
    /// <param name="lease">The active workspace Twitch session lease.</param>
    /// <param name="rawIdentifier">The user ID or login name supplied by the action parameters.</param>
    /// <param name="parameterName">The parameter name for error reporting.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved numeric Twitch user ID.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="rawIdentifier"/> is blank or the user login cannot be found.</exception>
    internal static async ValueTask<string> ResolveUserIdAsync(
        TwitchWorkspaceSessionLease lease,
        string? rawIdentifier,
        string parameterName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        cancellationToken.ThrowIfCancellationRequested();

        string cleaned = (rawIdentifier ?? string.Empty).Trim().TrimStart('@').Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new ArgumentException($"Parameter '{parameterName}' is required.", parameterName);
        }

        if (IsAsciiDigitsOnly(cleaned))
        {
            return cleaned;
        }

        ResponseData<User>? response = await User
            .GetUsers(lease.TwitchSession, logins: [cleaned])
            .ConfigureAwait(false);

        ResponseData<User> validated = EnsureSuccess(response, "users.get");
        string? resolvedId = validated.Data is { Count: > 0 } data ? data[0].Id : null;
        return string.IsNullOrWhiteSpace(resolvedId)
            ? throw new ArgumentException($"Twitch user '{cleaned}' was not found.", parameterName)
            : resolvedId;
    }

    /// <summary>
    /// Retrieves a required trimmed non-whitespace string parameter.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The primary parameter key.</param>
    /// <param name="fallbackKey">An optional alias parameter key.</param>
    /// <returns>The trimmed parameter value.</returns>
    /// <exception cref="ArgumentException">Thrown when the parameter is missing or blank.</exception>
    internal static string GetRequiredString(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        string? fallbackKey = null)
    {
        string? value = GetOptionalString(parameters, key)
            ?? (fallbackKey is not null ? GetOptionalString(parameters, fallbackKey) : null);

        return value ?? throw new ArgumentException($"Parameter '{key}' is required.", key);
    }

    /// <summary>
    /// Retrieves an optional trimmed string parameter, returning <see langword="null"/> when missing or blank.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The trimmed string, or <see langword="null"/>.</returns>
    internal static string? GetOptionalString(IReadOnlyDictionary<string, string> parameters, string key) =>
        parameters.TryGetValue(key, out string? rawValue) && !string.IsNullOrWhiteSpace(rawValue)
            ? rawValue.Trim()
            : null;

    /// <summary>
    /// Retrieves a required integer parameter and validates optional inclusive bounds.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <param name="min">Optional inclusive minimum value.</param>
    /// <param name="max">Optional inclusive maximum value.</param>
    /// <returns>The parsed integer value.</returns>
    /// <exception cref="ArgumentException">Thrown when the parameter is missing or not a valid integer.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the integer falls outside [<paramref name="min"/>, <paramref name="max"/>].</exception>
    internal static int GetRequiredInt(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        int? min = null,
        int? max = null)
    {
        string raw = GetRequiredString(parameters, key);
        return ParseInt(raw, key, min, max);
    }

    /// <summary>
    /// Retrieves an optional integer parameter and validates optional inclusive bounds when present.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <param name="min">Optional inclusive minimum value.</param>
    /// <param name="max">Optional inclusive maximum value.</param>
    /// <returns>The parsed integer value, or <see langword="null"/> when omitted.</returns>
    /// <exception cref="ArgumentException">Thrown when a provided value is not a valid integer.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the integer falls outside [<paramref name="min"/>, <paramref name="max"/>].</exception>
    internal static int? GetOptionalInt(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        int? min = null,
        int? max = null)
    {
        string? raw = GetOptionalString(parameters, key);
        return raw is null ? null : ParseInt(raw, key, min, max);
    }

    /// <summary>
    /// Retrieves a required boolean parameter.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed boolean value.</returns>
    /// <exception cref="ArgumentException">Thrown when the parameter is missing or not a valid boolean.</exception>
    internal static bool GetRequiredBool(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string raw = GetRequiredString(parameters, key);
        return bool.TryParse(raw, out bool parsed)
            ? parsed
            : throw new ArgumentException($"Parameter '{key}' must be a valid boolean ('true' or 'false').", key);
    }

    /// <summary>
    /// Retrieves an optional boolean parameter.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed boolean value, or <see langword="null"/> when omitted.</returns>
    /// <exception cref="ArgumentException">Thrown when a provided value is not a valid boolean.</exception>
    internal static bool? GetOptionalBool(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string? raw = GetOptionalString(parameters, key);
        return raw is null
            ? null
            : bool.TryParse(raw, out bool parsed)
                ? parsed
                : throw new ArgumentException($"Parameter '{key}' must be a valid boolean ('true' or 'false').", key);
    }

    /// <summary>
    /// Retrieves a required non-empty <see cref="Guid"/> parameter.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed non-empty <see cref="Guid"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when the parameter is missing, invalid, or <see cref="Guid.Empty"/>.</exception>
    internal static Guid GetRequiredGuid(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string raw = GetRequiredString(parameters, key);
        return ParseNonEmptyGuid(raw, key);
    }

    /// <summary>
    /// Retrieves an optional non-empty <see cref="Guid"/> parameter.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed non-empty <see cref="Guid"/>, or <see langword="null"/> when omitted.</returns>
    /// <exception cref="ArgumentException">Thrown when a provided value is invalid or <see cref="Guid.Empty"/>.</exception>
    internal static Guid? GetOptionalGuid(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string? raw = GetOptionalString(parameters, key);
        return raw is null ? null : ParseNonEmptyGuid(raw, key);
    }

    /// <summary>
    /// Retrieves a required UTC <see cref="DateTime"/> parameter parsed with <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed UTC <see cref="DateTime"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when the parameter is missing or cannot be parsed as a timestamp.</exception>
    internal static DateTime GetRequiredUtcDateTime(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string raw = GetRequiredString(parameters, key);
        return ParseUtcDateTime(raw, key);
    }

    /// <summary>
    /// Retrieves an optional UTC <see cref="DateTime"/> parameter parsed with <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <param name="parameters">The resolved action parameters.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed UTC <see cref="DateTime"/>, or <see langword="null"/> when omitted.</returns>
    /// <exception cref="ArgumentException">Thrown when a provided value cannot be parsed as a timestamp.</exception>
    internal static DateTime? GetOptionalUtcDateTime(IReadOnlyDictionary<string, string> parameters, string key)
    {
        string? raw = GetOptionalString(parameters, key);
        return raw is null ? null : ParseUtcDateTime(raw, key);
    }

    /// <summary>
    /// Parses a comma/semicolon-separated (and optionally newline-separated) list into trimmed non-empty entries.
    /// </summary>
    /// <param name="rawValue">The raw delimited string.</param>
    /// <param name="allowNewlines">Whether CR/LF characters also delimit items.</param>
    /// <returns>The list of non-empty trimmed items.</returns>
    internal static IReadOnlyList<string> ParseList(string rawValue, bool allowNewlines = false)
    {
        char[] separators = allowNewlines ? _commaSemicolonNewlineSeparators : _commaSemicolonSeparators;
        return [.. rawValue.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    /// <summary>
    /// Validates that a string length does not exceed <paramref name="maxLength"/>.
    /// </summary>
    /// <param name="value">The string to validate.</param>
    /// <param name="maxLength">The inclusive maximum character length.</param>
    /// <param name="parameterName">The parameter name for exception reporting.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="value"/> exceeds <paramref name="maxLength"/> characters.</exception>
    internal static void ValidateMaxLength(string value, int maxLength, string parameterName)
    {
        if (value.Length > maxLength)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value.Length,
                $"Parameter '{parameterName}' must be {maxLength} characters or fewer.");
        }
    }

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Determines whether <paramref name="value"/> consists solely of ASCII decimal digits.
    /// </summary>
    /// <param name="value">The non-empty candidate string.</param>
    /// <returns><see langword="true"/> if every character is an ASCII digit; otherwise, <see langword="false"/>.</returns>
    private static bool IsAsciiDigitsOnly(string value)
    {
        foreach (char c in value)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return value.Length > 0;
    }

    /// <summary>
    /// Parses an integer value and validates optional inclusive bounds.
    /// </summary>
    /// <param name="raw">The raw string value.</param>
    /// <param name="key">The parameter key.</param>
    /// <param name="min">Optional inclusive minimum.</param>
    /// <param name="max">Optional inclusive maximum.</param>
    /// <returns>The parsed integer.</returns>
    private static int ParseInt(string raw, string key, int? min, int? max)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            throw new ArgumentException($"Parameter '{key}' must be a valid integer.", key);
        }

        if ((min.HasValue && (value < min.Value)) || (max.HasValue && (value > max.Value)))
        {
            string rangeText = min.HasValue && max.HasValue
                ? $"between {min.Value} and {max.Value}"
                : min.HasValue
                    ? $"greater than or equal to {min.Value}"
                    : $"less than or equal to {max!.Value}";

            throw new ArgumentOutOfRangeException(key, value, $"Parameter '{key}' must be {rangeText}.");
        }

        return value;
    }

    /// <summary>
    /// Parses a non-empty <see cref="Guid"/> string.
    /// </summary>
    /// <param name="raw">The raw GUID string.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed <see cref="Guid"/>.</returns>
    private static Guid ParseNonEmptyGuid(string raw, string key) =>
        !Guid.TryParse(raw, out Guid parsed) || parsed == Guid.Empty
            ? throw new ArgumentException($"Parameter '{key}' must be a valid non-empty GUID.", key)
            : parsed;

    /// <summary>
    /// Parses a UTC <see cref="DateTime"/> string using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <param name="raw">The raw timestamp string.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The parsed UTC <see cref="DateTime"/>.</returns>
    private static DateTime ParseUtcDateTime(string raw, string key) =>
        DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTimeOffset parsed)
            ? parsed.UtcDateTime
            : throw new ArgumentException($"Parameter '{key}' must be a valid date/time timestamp.", key);

    #endregion Private Methods
}
