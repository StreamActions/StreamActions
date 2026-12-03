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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Templates.Handlers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Counters;

/// <summary>
/// Default implementation of <see cref="ICounterService"/> wrapping <see cref="ICounterStore"/>,
/// <see cref="IStreamStatusProvider"/>, and <see cref="IStreamActionsLocalizer"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="CounterService"/> class.
/// </para>
/// </remarks>
/// <param name="counterStore">Optional counter persistence store.</param>
/// <param name="streamStatusProvider">Optional stream status provider.</param>
/// <param name="localizer">Optional localizer.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class CounterService(
    ICounterStore? counterStore = null,
    IStreamStatusProvider? streamStatusProvider = null,
    IStreamActionsLocalizer? localizer = null) : ICounterService
{
    /// <summary>
    /// Fallback English prefix when a counter is incremented in parameterized mode without localization.
    /// </summary>
    private const string _fallbackIncreasedPrefix = "[Increased] ";

    /// <summary>
    /// Fallback English prefix when a counter is decremented in parameterized mode without localization.
    /// </summary>
    private const string _fallbackDecreasedPrefix = "[Decreased] ";

    /// <summary>
    /// Fallback English prefix when a counter is set in parameterized mode without localization.
    /// </summary>
    private const string _fallbackSetPrefix = "[Set] ";

    /// <summary>
    /// Optional counter persistence store.
    /// </summary>
    private readonly ICounterStore? _counterStore = counterStore;

    /// <summary>
    /// Optional stream status provider used to resolve the active game/category for per-game counters.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider = streamStatusProvider;

    /// <summary>
    /// Optional localizer used to format counter mutation prefixes.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public async ValueTask<WorkspaceCounterInfo?> GetAsync(
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedName = NormalizeCounterName(counterName);
        if (this._counterStore is null)
        {
            return null;
        }

        string resolvedCategory = await this.ResolveGameCategoryAsync(
            workspaceId,
            scopeMode,
            gameCategory,
            platformId: null,
            cancellationToken).ConfigureAwait(false);

        return await this._counterStore
            .GetAsync(workspaceId, normalizedName, scopeMode, resolvedCategory, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        this._counterStore is null
            ? []
            : await this._counterStore.GetAllAsync(workspaceId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async ValueTask<long> GetTotalAsync(
        Guid workspaceId,
        string counterName,
        CancellationToken cancellationToken = default)
    {
        string normalizedName = NormalizeCounterName(counterName);
        if (this._counterStore is null)
        {
            return 0L;
        }

        IReadOnlyList<WorkspaceCounterInfo> counters = await this._counterStore
            .GetAllAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        bool hasPerGame = false;
        long perGameTotal = 0L;
        long globalTotal = 0L;

        foreach (WorkspaceCounterInfo counter in counters)
        {
            if (!string.Equals(counter.CounterName.Trim(), normalizedName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (counter.ScopeMode == CounterScopeMode.PerGame)
            {
                hasPerGame = true;
                perGameTotal += counter.CurrentValue;
            }
            else
            {
                globalTotal += counter.CurrentValue;
            }
        }

        return hasPerGame ? perGameTotal : globalTotal;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceCounterInfo> IncrementAsync(
        Guid workspaceId,
        string counterName,
        long delta = 1,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delta);
        string normalizedName = NormalizeCounterName(counterName);
        ICounterStore store = this.RequireCounterStore();

        string resolvedCategory = await this.ResolveGameCategoryAsync(
            workspaceId,
            scopeMode,
            gameCategory,
            platformId: null,
            cancellationToken).ConfigureAwait(false);

        return await store
            .AdjustAsync(workspaceId, normalizedName, delta, scopeMode, resolvedCategory, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceCounterInfo> DecrementAsync(
        Guid workspaceId,
        string counterName,
        long delta = 1,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delta);
        string normalizedName = NormalizeCounterName(counterName);
        ICounterStore store = this.RequireCounterStore();

        string resolvedCategory = await this.ResolveGameCategoryAsync(
            workspaceId,
            scopeMode,
            gameCategory,
            platformId: null,
            cancellationToken).ConfigureAwait(false);

        return await store
            .AdjustAsync(workspaceId, normalizedName, -delta, scopeMode, resolvedCategory, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceCounterInfo> SetAsync(
        Guid workspaceId,
        string counterName,
        long value,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedName = NormalizeCounterName(counterName);
        ICounterStore store = this.RequireCounterStore();

        string resolvedCategory = await this.ResolveGameCategoryAsync(
            workspaceId,
            scopeMode,
            gameCategory,
            platformId: null,
            cancellationToken).ConfigureAwait(false);

        return await store
            .SetAsync(workspaceId, normalizedName, value, scopeMode, resolvedCategory, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<WorkspaceCounterInfo> ResetAsync(
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default) =>
        this.SetAsync(workspaceId, counterName, 0L, scopeMode, gameCategory, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode = CounterScopeMode.Global,
        string? gameCategory = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedName = NormalizeCounterName(counterName);
        if (this._counterStore is null)
        {
            return false;
        }

        string resolvedCategory = await this.ResolveGameCategoryAsync(
            workspaceId,
            scopeMode,
            gameCategory,
            platformId: null,
            cancellationToken).ConfigureAwait(false);

        return await this._counterStore
            .DeleteAsync(workspaceId, normalizedName, scopeMode, resolvedCategory, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<CounterCommandExecutionResult> ExecuteCommandBehaviorAsync(
        CounterCommandExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string normalizedName = NormalizeCounterName(request.CounterName);
        ICounterStore store = this.RequireCounterStore();

        string resolvedCategory = await this.ResolveGameCategoryAsync(
            request.WorkspaceId,
            request.ScopeMode,
            request.GameCategory,
            request.PlatformId,
            cancellationToken).ConfigureAwait(false);

        switch (request.UsageBehavior)
        {
            case CounterUsageBehavior.None:
            case CounterUsageBehavior.ReadOnly:
                return await ReadResultAsync(store, request.WorkspaceId, normalizedName, request.ScopeMode, resolvedCategory, cancellationToken).ConfigureAwait(false);

            case CounterUsageBehavior.IncrementOnUse:
                return await this.AdjustResultAsync(
                    store,
                    request.WorkspaceId,
                    normalizedName,
                    1L,
                    request.ScopeMode,
                    resolvedCategory,
                    includePrefix: false,
                    cancellationToken).ConfigureAwait(false);

            case CounterUsageBehavior.DecrementOnUse:
                return await this.AdjustResultAsync(
                    store,
                    request.WorkspaceId,
                    normalizedName,
                    -1L,
                    request.ScopeMode,
                    resolvedCategory,
                    includePrefix: false,
                    cancellationToken).ConfigureAwait(false);

            case CounterUsageBehavior.ResetToZero:
                return await this.SetResultAsync(
                    store,
                    request.WorkspaceId,
                    normalizedName,
                    0L,
                    request.ScopeMode,
                    resolvedCategory,
                    CounterMutationKind.Reset,
                    includePrefix: false,
                    cancellationToken).ConfigureAwait(false);

            case CounterUsageBehavior.SetFromArg1:
                return request.Arguments is { Count: > 0 }
                    && long.TryParse(request.Arguments[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long setValue)
                    ? await this.SetResultAsync(
                        store,
                        request.WorkspaceId,
                        normalizedName,
                        setValue,
                        request.ScopeMode,
                        resolvedCategory,
                        CounterMutationKind.Set,
                        includePrefix: false,
                        cancellationToken).ConfigureAwait(false)
                    : await ReadResultAsync(store, request.WorkspaceId, normalizedName, request.ScopeMode, resolvedCategory, cancellationToken).ConfigureAwait(false);

            case CounterUsageBehavior.Parameterized:
                if (!request.CanMutate
                    || request.Arguments is null
                    || request.Arguments.Count == 0
                    || string.IsNullOrWhiteSpace(request.Arguments[0]))
                {
                    return await ReadResultAsync(store, request.WorkspaceId, normalizedName, request.ScopeMode, resolvedCategory, cancellationToken).ConfigureAwait(false);
                }

                string arg0 = request.Arguments[0].Trim();
                return TryParseParameterizedDelta(arg0, out long delta)
                    ? await this.AdjustResultAsync(
                        store,
                        request.WorkspaceId,
                        normalizedName,
                        delta,
                        request.ScopeMode,
                        resolvedCategory,
                        includePrefix: !request.SuppressPrefix,
                        cancellationToken).ConfigureAwait(false)
                    : long.TryParse(arg0, NumberStyles.None, CultureInfo.InvariantCulture, out long targetValue)
                    ? await this.SetResultAsync(
                        store,
                        request.WorkspaceId,
                        normalizedName,
                        targetValue,
                        request.ScopeMode,
                        resolvedCategory,
                        CounterMutationKind.Set,
                        includePrefix: !request.SuppressPrefix,
                        cancellationToken).ConfigureAwait(false)
                    : await ReadResultAsync(store, request.WorkspaceId, normalizedName, request.ScopeMode, resolvedCategory, cancellationToken).ConfigureAwait(false);

            default:
                return await ReadResultAsync(store, request.WorkspaceId, normalizedName, request.ScopeMode, resolvedCategory, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the counter value without mutating storage.
    /// </summary>
    private static async ValueTask<CounterCommandExecutionResult> ReadResultAsync(
        ICounterStore store,
        Guid workspaceId,
        string counterName,
        CounterScopeMode scopeMode,
        string gameCategory,
        CancellationToken cancellationToken)
    {
        WorkspaceCounterInfo? existing = await store
            .GetAsync(workspaceId, counterName, scopeMode, gameCategory, cancellationToken)
            .ConfigureAwait(false);

        long currentValue = existing?.CurrentValue ?? 0L;
        return new CounterCommandExecutionResult(
            counterName,
            scopeMode,
            gameCategory,
            existing?.CurrentValue,
            currentValue,
            CounterMutationKind.Read,
            currentValue.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Adjusts a counter by <paramref name="delta"/> and formats the result with an optional localized prefix.
    /// </summary>
    private async ValueTask<CounterCommandExecutionResult> AdjustResultAsync(
        ICounterStore store,
        Guid workspaceId,
        string counterName,
        long delta,
        CounterScopeMode scopeMode,
        string gameCategory,
        bool includePrefix,
        CancellationToken cancellationToken)
    {
        WorkspaceCounterInfo updated = await store
            .AdjustAsync(workspaceId, counterName, delta, scopeMode, gameCategory, cancellationToken)
            .ConfigureAwait(false);

        CounterMutationKind kind = delta >= 0L ? CounterMutationKind.Incremented : CounterMutationKind.Decremented;
        string formattedValue = updated.CurrentValue.ToString(CultureInfo.InvariantCulture);
        string output = formattedValue;

        if (includePrefix && delta != 0L)
        {
            string key = delta > 0L ? CounterTagHelper.IncreasedPrefixKey : CounterTagHelper.DecreasedPrefixKey;
            string prefix = await this.GetLocalizedPrefixAsync(workspaceId, key, cancellationToken).ConfigureAwait(false);
            output = prefix + formattedValue;
        }

        return new CounterCommandExecutionResult(
            counterName,
            scopeMode,
            gameCategory,
            updated.CurrentValue - delta,
            updated.CurrentValue,
            kind,
            output);
    }

    /// <summary>
    /// Sets a counter to an explicit value and formats the result with an optional localized prefix.
    /// </summary>
    private async ValueTask<CounterCommandExecutionResult> SetResultAsync(
        ICounterStore store,
        Guid workspaceId,
        string counterName,
        long value,
        CounterScopeMode scopeMode,
        string gameCategory,
        CounterMutationKind kind,
        bool includePrefix,
        CancellationToken cancellationToken)
    {
        WorkspaceCounterInfo updated = await store
            .SetAsync(workspaceId, counterName, value, scopeMode, gameCategory, cancellationToken)
            .ConfigureAwait(false);

        string formattedValue = updated.CurrentValue.ToString(CultureInfo.InvariantCulture);
        string output = formattedValue;

        if (includePrefix)
        {
            string prefix = await this.GetLocalizedPrefixAsync(workspaceId, CounterTagHelper.SetPrefixKey, cancellationToken).ConfigureAwait(false);
            output = prefix + formattedValue;
        }

        return new CounterCommandExecutionResult(
            counterName,
            scopeMode,
            gameCategory,
            null,
            updated.CurrentValue,
            kind,
            output);
    }

    /// <summary>
    /// Resolves the localized prefix string for a counter mutation, falling back to canonical <c>en-US</c> prefixes.
    /// </summary>
    private async ValueTask<string> GetLocalizedPrefixAsync(
        Guid workspaceId,
        string key,
        CancellationToken cancellationToken)
    {
        if (this._localizer is not null)
        {
            string? localized = await this._localizer
                .GetStringAsync(workspaceId, "core", key, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (localized is not null)
            {
                return localized;
            }
        }

        return key switch
        {
            CounterTagHelper.IncreasedPrefixKey => _fallbackIncreasedPrefix,
            CounterTagHelper.DecreasedPrefixKey => _fallbackDecreasedPrefix,
            CounterTagHelper.SetPrefixKey => _fallbackSetPrefix,
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Resolves the game/category key for <paramref name="scopeMode"/>, querying <see cref="IStreamStatusProvider"/> when omitted for <see cref="CounterScopeMode.PerGame"/>.
    /// </summary>
    private async ValueTask<string> ResolveGameCategoryAsync(
        Guid workspaceId,
        CounterScopeMode scopeMode,
        string? gameCategory,
        string? platformId,
        CancellationToken cancellationToken)
    {
        if (scopeMode != CounterScopeMode.PerGame)
        {
            return string.Empty;
        }

        string? resolved = gameCategory;
        if (string.IsNullOrWhiteSpace(resolved) && this._streamStatusProvider is not null)
        {
            resolved = await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(workspaceId, platformId, cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(resolved) && !string.IsNullOrWhiteSpace(platformId))
            {
                resolved = await this._streamStatusProvider
                    .GetCurrentGameCategoryAsync(workspaceId, platformId: null, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return string.IsNullOrWhiteSpace(resolved) ? string.Empty : resolved.Trim();
    }

    /// <summary>
    /// Returns the configured <see cref="ICounterStore"/> or throws <see cref="InvalidOperationException"/> when unavailable.
    /// </summary>
    private ICounterStore RequireCounterStore() =>
        this._counterStore ?? throw new InvalidOperationException("A counter store is required for counter operations.");

    /// <summary>
    /// Attempts to parse a parameterized counter delta argument (<c>+</c>, <c>-</c>, <c>+N</c>, or <c>-N</c>).
    /// </summary>
    /// <param name="arg">The argument string to parse.</param>
    /// <param name="delta">
    /// When this method returns <see langword="true"/>, contains the non-zero signed delta; otherwise, <c>0</c>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when <paramref name="arg"/> represents a valid non-zero delta; otherwise, <see langword="false"/>.
    /// </returns>
    internal static bool TryParseParameterizedDelta(string? arg, out long delta)
    {
        if (string.IsNullOrWhiteSpace(arg))
        {
            delta = 0L;
            return false;
        }

        ReadOnlySpan<char> trimmed = arg.AsSpan().Trim();
        if (trimmed is "+")
        {
            delta = 1L;
            return true;
        }

        if (trimmed is "-")
        {
            delta = -1L;
            return true;
        }

        if (trimmed.Length > 1
            && trimmed[0] == '+'
            && long.TryParse(trimmed[1..], NumberStyles.None, CultureInfo.InvariantCulture, out long addAmount)
            && addAmount > 0L)
        {
            delta = addAmount;
            return true;
        }

        if (trimmed.Length > 1
            && trimmed[0] == '-'
            && long.TryParse(trimmed[1..], NumberStyles.None, CultureInfo.InvariantCulture, out long subAmount)
            && subAmount > 0L)
        {
            delta = -subAmount;
            return true;
        }

        delta = 0L;
        return false;
    }

    /// <summary>
    /// Normalizes a counter name to trimmed lowercase invariant.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes counter names to lowercase invariant.")]
    private static string NormalizeCounterName(string counterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(counterName);
        return counterName.Trim().ToLowerInvariant();
    }
}
