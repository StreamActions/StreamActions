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
using StreamActions.Core.Commands;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Implements the built-in <c>!bot cup clear [cupSlugOrId]</c> and <c>!cup clear [cupSlugOrId]</c> command (<c>bot.cup</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="CupCommandHandler"/> class for dependency injection.
/// </para>
/// </remarks>
/// <param name="cupService">Optional overlay physics cup service.</param>
/// <param name="scopeFactory">Optional DI scope factory for resolving <see cref="IPermissionService"/>.</param>
/// <param name="localizer">Optional localizer for bot responses.</param>
[Command(
    "cup",
    AllowCustomOverride = true,
    Description = "Controls overlay physics cups such as clearing active tokens.")]
[method: ActivatorUtilitiesConstructor]
public sealed class CupCommandHandler(
    IOverlayCupService? cupService = null,
    IServiceScopeFactory? scopeFactory = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!cup</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["cup"];

    /// <summary>
    /// Localization module name for overlay cup command replies.
    /// </summary>
    private const string _overlaysModuleName = "overlays";

    /// <summary>
    /// Canonical usage string returned when arguments are unrecognized.
    /// </summary>
    private const string _usageSummary = "!bot cup clear [cupSlugOrId]";

    /// <summary>
    /// Optional overlay physics cup service.
    /// </summary>
    private readonly IOverlayCupService? _cupService = cupService;

    /// <summary>
    /// Optional DI scope factory for resolving <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory = scopeFactory;

    /// <summary>
    /// Optional explicit permission service override used by unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot replies.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="CupCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for unit testing.
    /// </summary>
    /// <param name="permissionService">The permission service instance, or <see langword="null"/>.</param>
    /// <param name="cupService">Optional overlay physics cup service.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal CupCommandHandler(
        IPermissionService? permissionService,
        IOverlayCupService? cupService = null,
        IStreamActionsLocalizer? localizer = null)
        : this(cupService, scopeFactory: null, localizer) =>
        this._permissionService = permissionService;

    /// <inheritdoc />
    public string CommandId => "bot.cup";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "cup";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => null;

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Sub-command verbs are normalized to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        IOverlayCupService? cupService = this._cupService
            ?? (context.Services?.GetService(typeof(IOverlayCupService)) as IOverlayCupService);

        if (cupService is null)
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "cupServiceUnavailable",
                "{sender}, the overlay cup service is unavailable.",
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string action = context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0])
            ? string.Empty
            : context.Arguments[0].Trim().ToLowerInvariant();

        if (!string.Equals(action, "clear", StringComparison.Ordinal))
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "cupUsage",
                "{sender}, usage: {1}",
                [_usageSummary],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        bool allowed = await this.CheckAnyPermissionAsync(
            context,
            [BuiltInPermissionKeys.UiOverlaysEdit, BuiltInPermissionKeys.UiOverlaysPanic],
            cancellationToken).ConfigureAwait(false);

        if (!allowed)
        {
            context.Result = CommandDispatchResult.Rejected(
                CommandDispatchStatus.PermissionDenied,
                context.MatchedTrigger,
                $"You lack permission ({BuiltInPermissionKeys.UiOverlaysEdit} or {BuiltInPermissionKeys.UiOverlaysPanic}) to clear the overlay cup.");
            return;
        }

        string targetCup = context.Arguments.Count >= 2 && !string.IsNullOrWhiteSpace(context.Arguments[1])
            ? context.Arguments[1].Trim()
            : "default";

        CupStateSnapshot? cleared = await cupService
            .ClearCupAsync(context.Invocation.WorkspaceId, targetCup, cancellationToken)
            .ConfigureAwait(false);

        if (cleared is null && context.Arguments.Count < 2)
        {
            IReadOnlyList<CupStateSnapshot> existingCups = await cupService
                .ListCupsAsync(context.Invocation.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);
            if (existingCups.Count == 1)
            {
                cleared = await cupService
                    .ClearCupAsync(context.Invocation.WorkspaceId, existingCups[0].CupSlug, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (cleared is not null)
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "cupCleared",
                "{sender}, cleared overlay cup '{1}'.",
                [cleared.CupSlug],
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendReplyAsync(
                context,
                effectiveLocalizer,
                "cupNotFound",
                "{sender}, overlay cup '{1}' was not found.",
                [targetCup],
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Evaluates whether the invoking actor holds at least one of <paramref name="permissionKeys"/>.
    /// </summary>
    private async ValueTask<bool> CheckAnyPermissionAsync(
        BuiltInCommandContext context,
        IReadOnlyList<string> permissionKeys,
        CancellationToken cancellationToken)
    {
        IPermissionService? direct = this._permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);
        if (direct is not null)
        {
            foreach (string key in permissionKeys)
            {
                if (await direct.IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, key, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }

            return false;
        }

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? scoped = scope.ServiceProvider.GetService<IPermissionService>();
                if (scoped is not null)
                {
                    foreach (string key in permissionKeys)
                    {
                        if (await scoped.IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, key, cancellationToken).ConfigureAwait(false))
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }
        }

        return context.ActorIdentity.IsRoot
            || context.ActorIdentity.IsGlobalAdmin
            || context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Broadcaster);
    }

    /// <summary>
    /// Resolves a localized response template and sends it via <see cref="BuiltInCommandContext.SendReplyAsync"/>.
    /// </summary>
    private static async ValueTask SendReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        string? template = null;
        if (localizer is not null)
        {
            template = await localizer
                .GetResponseTemplateAsync(
                    context.Invocation.WorkspaceId,
                    _overlaysModuleName,
                    responseKey,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        string formatted = CommandResponseFormatter.FormatTemplate(
            template ?? fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }
}
