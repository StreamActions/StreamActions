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

namespace StreamActions.Core.Quotes;

/// <summary>
/// Built-in core plugin (<c>core.quotes</c>) registering <c>!quote</c>, <c>!addquote</c>, <c>!editquote</c>,
/// <c>!delquote</c>, and <c>!bot quote</c> sub-commands along with quote permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="QuotesPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="quoteHandler">Optional explicit <see cref="QuoteCommandHandler"/>.</param>
/// <param name="addQuoteHandler">Optional explicit <see cref="AddQuoteCommandHandler"/>.</param>
/// <param name="editQuoteHandler">Optional explicit <see cref="EditQuoteCommandHandler"/>.</param>
/// <param name="delQuoteHandler">Optional explicit <see cref="DelQuoteCommandHandler"/>.</param>
public sealed class QuotesPlugin(
    QuoteCommandHandler? quoteHandler = null,
    AddQuoteCommandHandler? addQuoteHandler = null,
    EditQuoteCommandHandler? editQuoteHandler = null,
    DelQuoteCommandHandler? delQuoteHandler = null) : IPlugin
{
    /// <summary>
    /// Optional explicit <see cref="QuoteCommandHandler"/> instance.
    /// </summary>
    private readonly QuoteCommandHandler? _quoteHandler = quoteHandler;

    /// <summary>
    /// Optional explicit <see cref="AddQuoteCommandHandler"/> instance.
    /// </summary>
    private readonly AddQuoteCommandHandler? _addQuoteHandler = addQuoteHandler;

    /// <summary>
    /// Optional explicit <see cref="EditQuoteCommandHandler"/> instance.
    /// </summary>
    private readonly EditQuoteCommandHandler? _editQuoteHandler = editQuoteHandler;

    /// <summary>
    /// Optional explicit <see cref="DelQuoteCommandHandler"/> instance.
    /// </summary>
    private readonly DelQuoteCommandHandler? _delQuoteHandler = delQuoteHandler;

    /// <inheritdoc/>
    public string Id => "core.quotes";

    /// <inheritdoc/>
    public string Name => "Quotes";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._quoteHandler ?? context.Services.GetService(typeof(QuoteCommandHandler)) as QuoteCommandHandler);
            RegisterIfPresent(registry, this._addQuoteHandler ?? context.Services.GetService(typeof(AddQuoteCommandHandler)) as AddQuoteCommandHandler);
            RegisterIfPresent(registry, this._editQuoteHandler ?? context.Services.GetService(typeof(EditQuoteCommandHandler)) as EditQuoteCommandHandler);
            RegisterIfPresent(registry, this._delQuoteHandler ?? context.Services.GetService(typeof(DelQuoteCommandHandler)) as DelQuoteCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    BuiltInPermissionKeys.FeatureQuotes,
                    PermissionCategories.Features,
                    "Quotes",
                    "Enables channel quotes within a workspace.",
                    IsGloballyGated: true));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    BuiltInPermissionKeys.UiQuotesManage,
                    PermissionCategories.Ui,
                    "Manage Quotes",
                    "Allows managing quotes in the web panel and chat commands.",
                    DefaultAllowedDesignations: broadcasterAndModerator));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Registers a built-in command handler when non-null and not already present in <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The target built-in command registry.</param>
    /// <param name="handler">The handler to register, if available.</param>
    private static void RegisterIfPresent(IBuiltInCommandRegistry registry, IBuiltInCommandHandler? handler)
    {
        if (handler is not null && registry.ResolveByCommandId(handler.CommandId) is null)
        {
            registry.Register(handler);
        }
    }

    /// <summary>
    /// Registers a permission descriptor when not already registered in <paramref name="permissionRegistry"/>.
    /// </summary>
    /// <param name="permissionRegistry">The target permission registry.</param>
    /// <param name="descriptor">The descriptor to register.</param>
    private static void RegisterPermissionIfAbsent(IPermissionRegistry permissionRegistry, PermissionDescriptor descriptor)
    {
        if (permissionRegistry.GetByKey(descriptor.Key) is null)
        {
            permissionRegistry.Register(descriptor);
        }
    }
}
