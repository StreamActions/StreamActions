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

namespace StreamActions.Abstractions.Messaging;

/// <summary>
/// Represents a parsed command invocation extracted from an inbound message.
/// </summary>
public interface ICommandInvocation : IMessageEnvelope
{
    /// <summary>
    /// Gets the matched command prefix (for example, <c>!</c>), or empty for prefixless/slash invocations.
    /// </summary>
    string Prefix { get; }

    /// <summary>
    /// Gets the normalized lowercase command trigger without prefix.
    /// </summary>
    string Trigger { get; }

    /// <summary>
    /// Gets the parsed command arguments, with quoted arguments unquoted into individual entries.
    /// </summary>
    IReadOnlyList<string> Arguments { get; }

    /// <summary>
    /// Gets the raw unparsed argument string following the trigger, trimmed of leading and trailing whitespace.
    /// </summary>
    string RawArguments { get; }
}

