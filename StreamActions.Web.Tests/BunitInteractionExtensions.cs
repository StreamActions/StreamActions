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

using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace StreamActions.Web.Tests;

/// <summary>
/// Renderer-synchronized bUnit DOM interaction helpers that perform element lookup and event dispatch
/// atomically on the Blazor renderer dispatcher so background <see cref="IEventBus"/> re-renders cannot
/// invalidate event handler identifiers between lookup and dispatch.
/// </summary>
internal static class BunitInteractionExtensions
{
    /// <summary>
    /// Gets the default wait timeout for asynchronous bUnit state updates under parallel test execution.
    /// </summary>
    internal static TimeSpan DefaultWaitTimeout { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Finds an element matching <paramref name="cssSelector"/> and dispatches a click event atomically
    /// on the component renderer dispatcher.
    /// </summary>
    /// <typeparam name="TComponent">The rendered component type.</typeparam>
    /// <param name="component">The rendered bUnit component.</param>
    /// <param name="cssSelector">The CSS selector for the target element.</param>
    /// <param name="args">Optional mouse event arguments.</param>
    /// <returns>A <see cref="Task"/> that completes when the dispatched click handler finishes.</returns>
    internal static Task ClickElementAsync<TComponent>(
        this IRenderedComponent<TComponent> component,
        string cssSelector,
        MouseEventArgs? args = null)
        where TComponent : IComponent
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentException.ThrowIfNullOrWhiteSpace(cssSelector);

        MouseEventArgs eventArgs = args ?? new MouseEventArgs();
        return component.InvokeAsync(() => component.Find(cssSelector).ClickAsync(eventArgs));
    }

    /// <summary>
    /// Finds an element matching <paramref name="cssSelector"/> and dispatches a change event atomically
    /// on the component renderer dispatcher.
    /// </summary>
    /// <typeparam name="TComponent">The rendered component type.</typeparam>
    /// <param name="component">The rendered bUnit component.</param>
    /// <param name="cssSelector">The CSS selector for the target element.</param>
    /// <param name="value">The new value for the change event.</param>
    /// <returns>A <see cref="Task"/> that completes when the dispatched change handler finishes.</returns>
    internal static Task ChangeElementAsync<TComponent>(
        this IRenderedComponent<TComponent> component,
        string cssSelector,
        object? value)
        where TComponent : IComponent
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentException.ThrowIfNullOrWhiteSpace(cssSelector);

        ChangeEventArgs eventArgs = new() { Value = value };
        return component.InvokeAsync(() => component.Find(cssSelector).ChangeAsync(eventArgs));
    }
}
