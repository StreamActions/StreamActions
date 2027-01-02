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

using System.Globalization;

namespace StreamActions.Core.Templates.Handlers;

/// <summary>
/// Handles 1-based positional command argument tags <c>{1}</c> through <c>{9}</c>, returning <see cref="TagResult.Incomplete"/> when missing or empty.
/// </summary>
/// <example>
/// <code>{1}</code>
/// <code>Hello, {1}! You picked {2}.</code>
/// </example>
public sealed class PositionalArgumentTagHandler : ICommandTagHandler
{
    /// <summary>
    /// The zero-based index into <see cref="ITagEvaluationContext.Arguments"/>.
    /// </summary>
    private readonly int _zeroBasedIndex;

    /// <summary>
    /// Initializes a new <see cref="PositionalArgumentTagHandler"/> for a 1-based argument index (<c>1..9</c>).
    /// </summary>
    /// <param name="oneBasedIndex">The 1-based argument position.</param>
    public PositionalArgumentTagHandler(int oneBasedIndex)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(oneBasedIndex, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(oneBasedIndex, 9);

        this._zeroBasedIndex = oneBasedIndex - 1;
        this.TagName = oneBasedIndex.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public string TagName { get; }

    /// <inheritdoc />
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        return this._zeroBasedIndex >= context.Arguments.Count
            ? ValueTask.FromResult(TagResult.Incomplete)
            : ValueTask.FromResult(TagResult.FromNonEmpty(context.Arguments[this._zeroBasedIndex]));
    }
}

/// <summary>
/// Handles the <c>{args [startIndex [stopIndex]]}</c> tag, returning raw command arguments or an inclusive 1-based slice
/// capped at index <see cref="MaxArgumentIndex"/> (20).
/// </summary>
/// <remarks>
/// <para>
/// Bare <c>{args}</c> returns all raw arguments without truncation. Passing <c>startIndex</c> slices from that 1-based
/// index through the end, and passing an inclusive <c>stopIndex</c> returns only the requested range (allowing positional
/// access beyond <c>{9}</c>, such as <c>{args 10 10}</c>).
/// </para>
/// </remarks>
/// <example>
/// <code>{args}</code>
/// <code>{args 2}</code>
/// <code>{args 2 4}</code>
/// <code>{args 10 10}</code>
/// </example>
public sealed class ArgsTagHandler : ICommandTagHandler
{
    /// <summary>
    /// The maximum 1-based argument index accepted by <c>{args startIndex [stopIndex]}</c>.
    /// </summary>
    public const int MaxArgumentIndex = 20;

    /// <inheritdoc />
    public string TagName => "args";

    /// <inheritdoc />
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);
        cancellationToken.ThrowIfCancellationRequested();

        int startIndex = 1;
        int? stopIndex = null;
        if (unevaluatedArgs.Count > 0)
        {
            TagResult startResult = await unevaluatedArgs[0].EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            if (!startResult.IsComplete
                || !int.TryParse(startResult.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedStart)
                || parsedStart > MaxArgumentIndex)
            {
                return TagResult.Incomplete;
            }

            startIndex = Math.Max(1, parsedStart);
        }

        if (unevaluatedArgs.Count > 1)
        {
            TagResult stopResult = await unevaluatedArgs[1].EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            if (!stopResult.IsComplete
                || !int.TryParse(stopResult.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedStop))
            {
                return TagResult.Incomplete;
            }

            stopIndex = Math.Min(parsedStop, MaxArgumentIndex);
            if (stopIndex.Value < startIndex)
            {
                return TagResult.Incomplete;
            }
        }

        if (stopIndex is null && startIndex == 1 && !string.IsNullOrEmpty(context.RawArguments))
        {
            return TagResult.Complete(context.RawArguments);
        }

        int zeroBasedStart = startIndex - 1;
        if (zeroBasedStart >= context.Arguments.Count)
        {
            return TagResult.Incomplete;
        }

        IEnumerable<string> slice = context.Arguments.Skip(zeroBasedStart);
        if (stopIndex.HasValue)
        {
            int inclusiveEnd = Math.Min(stopIndex.Value, context.Arguments.Count);
            int count = inclusiveEnd - startIndex + 1;
            slice = slice.Take(count);
        }

        string joined = string.Join(' ', slice);
        return TagResult.FromNonEmpty(joined);
    }
}
