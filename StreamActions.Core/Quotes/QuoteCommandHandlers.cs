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
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Quotes;

/// <summary>
/// Shared helper methods for quote chat command handlers.
/// </summary>
internal static class QuoteCommandHelper
{
    /// <summary>
    /// Localization module name for quotes.
    /// </summary>
    internal const string _moduleName = "quotes";

    /// <summary>
    /// Fallback English notice when quotes service is unavailable.
    /// </summary>
    internal const string _fallbackUnavailable = "{sender}, quotes are currently unavailable.";

    /// <summary>
    /// Fallback English notice when the quotes feature is disabled for the workspace.
    /// </summary>
    internal const string _fallbackFeatureDisabled = "{sender}, quotes are disabled for this workspace.";

    /// <summary>
    /// Fallback English notice when no quotes exist in the workspace.
    /// </summary>
    internal const string _fallbackEmpty = "{sender}, there are no quotes saved yet.";

    /// <summary>
    /// Fallback English notice when a requested quote number does not exist.
    /// </summary>
    internal const string _fallbackNotFoundById = "{sender}, quote #{1} was not found.";

    /// <summary>
    /// Fallback English notice when a search query matches no quotes.
    /// </summary>
    internal const string _fallbackNotFoundBySearch = "{sender}, no quotes matched '{1}'.";

    /// <summary>
    /// Fallback English display format for a quote without game category metadata.
    /// </summary>
    internal const string _fallbackDisplay = "Quote #{1}: \"{2}\" — {3} ({4})";

    /// <summary>
    /// Fallback English display format for a quote with game category metadata.
    /// </summary>
    internal const string _fallbackDisplayWithGame = "Quote #{1}: \"{2}\" — {3} [{4}] ({5})";

    /// <summary>
    /// Fallback English confirmation when a quote is added.
    /// </summary>
    internal const string _fallbackAdded = "{sender}, added quote #{1}: \"{2}\"";

    /// <summary>
    /// Fallback English confirmation when a quote is edited.
    /// </summary>
    internal const string _fallbackEdited = "{sender}, updated quote #{1}: \"{2}\"";

    /// <summary>
    /// Fallback English confirmation when a quote is deleted.
    /// </summary>
    internal const string _fallbackDeleted = "{sender}, deleted quote #{1}.";

    /// <summary>
    /// Fallback English usage notice for <c>!addquote</c>.
    /// </summary>
    internal const string _fallbackAddUsage = "{sender}, usage: !addquote <text>";

    /// <summary>
    /// Fallback English usage notice for <c>!editquote</c>.
    /// </summary>
    internal const string _fallbackEditUsage = "{sender}, usage: !editquote <id> <text>";

    /// <summary>
    /// Fallback English usage notice for <c>!delquote</c>.
    /// </summary>
    internal const string _fallbackDelUsage = "{sender}, usage: !delquote <id>";

    /// <summary>
    /// Evaluates whether <see cref="BuiltInPermissionKeys.FeatureQuotes"/> is enabled for the workspace when <see cref="IPermissionService"/> is available.
    /// </summary>
    /// <param name="context">The built-in command execution context.</param>
    /// <param name="permissionService">Optional explicit permission service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when quotes are enabled or no permission service is configured; otherwise, <see langword="false"/>.</returns>
    internal static async ValueTask<bool> IsQuotesFeatureEnabledAsync(
        BuiltInCommandContext context,
        IPermissionService? permissionService,
        IServiceScopeFactory? scopeFactory,
        CancellationToken cancellationToken)
    {
        PlatformUserIdentity featureActor = context.ActorIdentity.IsRoot || context.ActorIdentity.IsGlobalAdmin
            ? context.ActorIdentity
            : new PlatformUserIdentity(
                context.Invocation.PlatformId,
                "__workspace__",
                "workspace",
                PlatformUserDesignations.Broadcaster);

        IPermissionService? direct = permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);
        if (direct is not null)
        {
            return await direct
                .IsAllowedAsync(context.Invocation.WorkspaceId, featureActor, BuiltInPermissionKeys.FeatureQuotes, cancellationToken)
                .ConfigureAwait(false);
        }

        if (scopeFactory is not null)
        {
            AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? scoped = scope.ServiceProvider.GetService<IPermissionService>();
                if (scoped is not null)
                {
                    return await scoped
                        .IsAllowedAsync(context.Invocation.WorkspaceId, featureActor, BuiltInPermissionKeys.FeatureQuotes, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Evaluates whether the invoking actor holds <see cref="BuiltInPermissionKeys.UiQuotesManage"/>.
    /// </summary>
    /// <param name="context">The built-in command execution context.</param>
    /// <param name="permissionService">Optional explicit permission service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if authorized to manage quotes; otherwise, <see langword="false"/>.</returns>
    internal static async ValueTask<bool> CanManageQuotesAsync(
        BuiltInCommandContext context,
        IPermissionService? permissionService,
        IServiceScopeFactory? scopeFactory,
        CancellationToken cancellationToken)
    {
        if (context.ActorIdentity.IsRoot
            || context.ActorIdentity.IsGlobalAdmin
            || context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Broadcaster))
        {
            return true;
        }

        IPermissionService? direct = permissionService
            ?? (context.Services?.GetService(typeof(IPermissionService)) as IPermissionService);
        if (direct is not null)
        {
            return await direct
                .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, BuiltInPermissionKeys.UiQuotesManage, cancellationToken)
                .ConfigureAwait(false);
        }

        if (scopeFactory is not null)
        {
            AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? scoped = scope.ServiceProvider.GetService<IPermissionService>();
                if (scoped is not null)
                {
                    return await scoped
                        .IsAllowedAsync(context.Invocation.WorkspaceId, context.ActorIdentity, BuiltInPermissionKeys.UiQuotesManage, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.ActorIdentity.Designations.HasFlag(PlatformUserDesignations.Moderator);
    }

    /// <summary>
    /// Parses a positive integer quote number from <paramref name="token"/>, allowing an optional leading <c>#</c>.
    /// </summary>
    /// <param name="token">The raw argument token.</param>
    /// <param name="quoteNumber">When this method returns <see langword="true"/>, contains the parsed positive quote number.</param>
    /// <returns><see langword="true"/> if parsed as a positive integer; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseQuoteNumber(string? token, out int quoteNumber)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            quoteNumber = 0;
            return false;
        }

        string normalized = token.Trim().TrimStart('#');
        return int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out quoteNumber)
            && quoteNumber > 0;
    }

    /// <summary>
    /// Extracts the remainder of <paramref name="rawArguments"/> after removing the first whitespace-delimited token.
    /// </summary>
    /// <param name="rawArguments">The raw argument string.</param>
    /// <returns>The trimmed remainder, or <see cref="string.Empty"/> when absent.</returns>
    internal static string ExtractRemainderAfterFirstToken(string? rawArguments)
    {
        if (string.IsNullOrWhiteSpace(rawArguments))
        {
            return string.Empty;
        }

        string trimmed = rawArguments.TrimStart();
        int index = 0;
        while (index < trimmed.Length && !char.IsWhiteSpace(trimmed[index]))
        {
            index++;
        }

        return index >= trimmed.Length ? string.Empty : trimmed[index..].Trim();
    }

    /// <summary>
    /// Formats and sends a localized quote display message for <paramref name="quote"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="quote">The quote to format.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply.</returns>
    internal static ValueTask SendQuoteDisplayAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        WorkspaceQuote quote,
        CancellationToken cancellationToken)
    {
        string numberText = quote.QuoteNumber.ToString(CultureInfo.InvariantCulture);
        string dateText = quote.CreatedAtUtc.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        return string.IsNullOrWhiteSpace(quote.GameCategory)
            ? SendReplyAsync(
                context,
                localizer,
                "quoteDisplay",
                _fallbackDisplay,
                [numberText, quote.Text, quote.AuthorDisplayName, dateText],
                cancellationToken)
            : SendReplyAsync(
                context,
                localizer,
                "quoteDisplayWithGame",
                _fallbackDisplayWithGame,
                [numberText, quote.Text, quote.AuthorDisplayName, quote.GameCategory, dateText],
                cancellationToken);
    }

    /// <summary>
    /// Resolves a localized response template from the <c>quotes</c> module and sends it through <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="responseKey">The response key within the <c>quotes</c> module.</param>
    /// <param name="fallbackTemplate">Fallback English template when localization is unavailable.</param>
    /// <param name="positionalArgs">Positional placeholder arguments.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply.</returns>
    internal static async ValueTask SendReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        IStreamActionsLocalizer? effectiveLocalizer = localizer ?? context.Localizer;
        string? template = null;

        if (effectiveLocalizer is not null)
        {
            template = await effectiveLocalizer
                .GetResponseTemplateAsync(
                    context.Invocation.WorkspaceId,
                    _moduleName,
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

    /// <summary>
    /// Rejects the command invocation due to disabled <see cref="BuiltInPermissionKeys.FeatureQuotes"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    internal static void RejectFeatureDisabled(BuiltInCommandContext context) =>
        context.Result = CommandDispatchResult.Rejected(
            CommandDispatchStatus.PermissionDenied,
            context.MatchedTrigger,
            "Quotes feature is disabled for this workspace.");
}

/// <summary>
/// Implements <c>!quote [id | search term]</c> and <c>!bot quote [id | search term | add | edit | del]</c> (<c>bot.quote</c>).
/// </summary>
[Command(
    "quote",
    Aliases = ["quotes"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Displays a random, numbered, or searched quote, or manages quotes via !bot quote.")]
public sealed class QuoteCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!quote</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["quote"];

    /// <summary>
    /// Optional quote service.
    /// </summary>
    private readonly IQuoteService? _quoteService;

    /// <summary>
    /// Optional DI scope factory for permission checks.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional explicit permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="QuoteCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public QuoteCommandHandler(
        IQuoteService? quoteService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(quoteService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="QuoteCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional direct permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal QuoteCommandHandler(
        IQuoteService? quoteService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._quoteService = quoteService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.quote";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "quote";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Sub-command verbs are normalized to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!await QuoteCommandHelper
            .IsQuotesFeatureEnabledAsync(context, this._permissionService, this._scopeFactory, cancellationToken)
            .ConfigureAwait(false))
        {
            QuoteCommandHelper.RejectFeatureDisabled(context);
            return;
        }

        IQuoteService? service = this._quoteService
            ?? (context.Services?.GetService(typeof(IQuoteService)) as IQuoteService);
        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (service is null)
        {
            await QuoteCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "quoteUnavailable",
                QuoteCommandHelper._fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;

        if (context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0]))
        {
            WorkspaceQuote? random = await service.GetRandomAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (random is null)
            {
                await QuoteCommandHelper.SendReplyAsync(
                    context,
                    effectiveLocalizer,
                    "quoteEmpty",
                    QuoteCommandHelper._fallbackEmpty,
                    [],
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            await QuoteCommandHelper.SendQuoteDisplayAsync(context, effectiveLocalizer, random, cancellationToken).ConfigureAwait(false);
            return;
        }

        string firstArg = context.Arguments[0].Trim();
        string lowerFirst = firstArg.ToLowerInvariant();

        if (context.IsSubCommandInvocation && lowerFirst is "add" or "edit" or "del" or "delete" or "remove")
        {
            await this.HandleSubManagementAsync(context, service, effectiveLocalizer, lowerFirst, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (QuoteCommandHelper.TryParseQuoteNumber(firstArg, out int quoteNumber))
        {
            WorkspaceQuote? byNumber = await service.GetByNumberAsync(workspaceId, quoteNumber, cancellationToken).ConfigureAwait(false);
            if (byNumber is null)
            {
                await QuoteCommandHelper.SendReplyAsync(
                    context,
                    effectiveLocalizer,
                    "quoteNotFoundById",
                    QuoteCommandHelper._fallbackNotFoundById,
                    [quoteNumber.ToString(CultureInfo.InvariantCulture)],
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            await QuoteCommandHelper.SendQuoteDisplayAsync(context, effectiveLocalizer, byNumber, cancellationToken).ConfigureAwait(false);
            return;
        }

        string searchTerm = string.IsNullOrWhiteSpace(context.RawArguments)
            ? string.Join(' ', context.Arguments).Trim()
            : context.RawArguments.Trim();

        IReadOnlyList<WorkspaceQuote> matches = await service.SearchAsync(workspaceId, searchTerm, cancellationToken).ConfigureAwait(false);
        if (matches.Count == 0)
        {
            await QuoteCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "quoteNotFoundBySearch",
                QuoteCommandHelper._fallbackNotFoundBySearch,
                [searchTerm],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await QuoteCommandHelper.SendQuoteDisplayAsync(context, effectiveLocalizer, matches[0], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot quote add|edit|del ...</c> management sub-commands after verifying <see cref="BuiltInPermissionKeys.UiQuotesManage"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="service">The resolved quote service.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="action">The normalized management verb.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    private async ValueTask HandleSubManagementAsync(
        BuiltInCommandContext context,
        IQuoteService service,
        IStreamActionsLocalizer? localizer,
        string action,
        CancellationToken cancellationToken)
    {
        if (!await QuoteCommandHelper
            .CanManageQuotesAsync(context, this._permissionService, this._scopeFactory, cancellationToken)
            .ConfigureAwait(false))
        {
            context.Result = CommandDispatchResult.Rejected(
                CommandDispatchStatus.PermissionDenied,
                context.MatchedTrigger,
                "You do not have permission to manage quotes.");
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        string remainder = QuoteCommandHelper.ExtractRemainderAfterFirstToken(context.RawArguments);
        if (string.IsNullOrWhiteSpace(remainder) && context.Arguments.Count > 1)
        {
            remainder = string.Join(' ', context.Arguments.Skip(1)).Trim();
        }

        switch (action)
        {
            case "add":
                if (string.IsNullOrWhiteSpace(remainder))
                {
                    await QuoteCommandHelper.SendReplyAsync(context, localizer, "quoteAddUsage", QuoteCommandHelper._fallbackAddUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                WorkspaceQuote added = await service
                    .AddQuoteAsync(workspaceId, remainder, context.Invocation.Sender.DisplayName, context.Invocation.PlatformId, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                await QuoteCommandHelper.SendReplyAsync(
                    context,
                    localizer,
                    "quoteAdded",
                    QuoteCommandHelper._fallbackAdded,
                    [added.QuoteNumber.ToString(CultureInfo.InvariantCulture), added.Text],
                    cancellationToken).ConfigureAwait(false);
                return;

            case "edit":
                if (context.Arguments.Count < 3 || !QuoteCommandHelper.TryParseQuoteNumber(context.Arguments[1], out int editId))
                {
                    await QuoteCommandHelper.SendReplyAsync(context, localizer, "quoteEditUsage", QuoteCommandHelper._fallbackEditUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                string newText = QuoteCommandHelper.ExtractRemainderAfterFirstToken(remainder);
                if (string.IsNullOrWhiteSpace(newText))
                {
                    newText = string.Join(' ', context.Arguments.Skip(2)).Trim();
                }

                if (string.IsNullOrWhiteSpace(newText))
                {
                    await QuoteCommandHelper.SendReplyAsync(context, localizer, "quoteEditUsage", QuoteCommandHelper._fallbackEditUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                WorkspaceQuote? updated = await service.EditQuoteAsync(workspaceId, editId, newText, cancellationToken).ConfigureAwait(false);
                if (updated is null)
                {
                    await QuoteCommandHelper.SendReplyAsync(
                        context,
                        localizer,
                        "quoteNotFoundById",
                        QuoteCommandHelper._fallbackNotFoundById,
                        [editId.ToString(CultureInfo.InvariantCulture)],
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                await QuoteCommandHelper.SendReplyAsync(
                    context,
                    localizer,
                    "quoteEdited",
                    QuoteCommandHelper._fallbackEdited,
                    [updated.QuoteNumber.ToString(CultureInfo.InvariantCulture), updated.Text],
                    cancellationToken).ConfigureAwait(false);
                return;

            default:
                if (context.Arguments.Count < 2 || !QuoteCommandHelper.TryParseQuoteNumber(context.Arguments[1], out int deleteId))
                {
                    await QuoteCommandHelper.SendReplyAsync(context, localizer, "quoteDelUsage", QuoteCommandHelper._fallbackDelUsage, [], cancellationToken).ConfigureAwait(false);
                    return;
                }

                bool deleted = await service.DeleteQuoteAsync(workspaceId, deleteId, cancellationToken).ConfigureAwait(false);
                if (!deleted)
                {
                    await QuoteCommandHelper.SendReplyAsync(
                        context,
                        localizer,
                        "quoteNotFoundById",
                        QuoteCommandHelper._fallbackNotFoundById,
                        [deleteId.ToString(CultureInfo.InvariantCulture)],
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                await QuoteCommandHelper.SendReplyAsync(
                    context,
                    localizer,
                    "quoteDeleted",
                    QuoteCommandHelper._fallbackDeleted,
                    [deleteId.ToString(CultureInfo.InvariantCulture)],
                    cancellationToken).ConfigureAwait(false);
                return;
        }
    }
}

/// <summary>
/// Implements <c>!addquote &lt;text&gt;</c> and <c>!bot addquote &lt;text&gt;</c> (<c>bot.addquote</c>).
/// </summary>
[Command(
    "addquote",
    DefaultPermissionKey = BuiltInPermissionKeys.UiQuotesManage,
    AllowCustomOverride = true,
    Description = "Adds a new channel quote and captures the live game category.")]
public sealed class AddQuoteCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!addquote</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["addquote"];

    /// <summary>
    /// Optional quote service.
    /// </summary>
    private readonly IQuoteService? _quoteService;

    /// <summary>
    /// Optional DI scope factory for permission checks.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional explicit permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="AddQuoteCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public AddQuoteCommandHandler(
        IQuoteService? quoteService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(quoteService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AddQuoteCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional direct permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal AddQuoteCommandHandler(
        IQuoteService? quoteService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._quoteService = quoteService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.addquote";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "addquote";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.UiQuotesManage;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!await QuoteCommandHelper
            .IsQuotesFeatureEnabledAsync(context, this._permissionService, this._scopeFactory, cancellationToken)
            .ConfigureAwait(false))
        {
            QuoteCommandHelper.RejectFeatureDisabled(context);
            return;
        }

        IQuoteService? service = this._quoteService
            ?? (context.Services?.GetService(typeof(IQuoteService)) as IQuoteService);
        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (service is null)
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteUnavailable", QuoteCommandHelper._fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string text = !string.IsNullOrWhiteSpace(context.RawArguments)
            ? context.RawArguments.Trim()
            : string.Join(' ', context.Arguments).Trim();

        if (string.IsNullOrWhiteSpace(text))
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteAddUsage", QuoteCommandHelper._fallbackAddUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        WorkspaceQuote created = await service
            .AddQuoteAsync(
                context.Invocation.WorkspaceId,
                text,
                context.Invocation.Sender.DisplayName,
                context.Invocation.PlatformId,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await QuoteCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "quoteAdded",
            QuoteCommandHelper._fallbackAdded,
            [created.QuoteNumber.ToString(CultureInfo.InvariantCulture), created.Text],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements <c>!editquote &lt;id&gt; &lt;text&gt;</c> and <c>!bot editquote &lt;id&gt; &lt;text&gt;</c> (<c>bot.editquote</c>).
/// </summary>
[Command(
    "editquote",
    DefaultPermissionKey = BuiltInPermissionKeys.UiQuotesManage,
    AllowCustomOverride = true,
    Description = "Updates the text of an existing channel quote by number.")]
public sealed class EditQuoteCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!editquote</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["editquote"];

    /// <summary>
    /// Optional quote service.
    /// </summary>
    private readonly IQuoteService? _quoteService;

    /// <summary>
    /// Optional DI scope factory for permission checks.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional explicit permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="EditQuoteCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public EditQuoteCommandHandler(
        IQuoteService? quoteService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(quoteService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="EditQuoteCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional direct permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal EditQuoteCommandHandler(
        IQuoteService? quoteService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._quoteService = quoteService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.editquote";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "editquote";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.UiQuotesManage;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!await QuoteCommandHelper
            .IsQuotesFeatureEnabledAsync(context, this._permissionService, this._scopeFactory, cancellationToken)
            .ConfigureAwait(false))
        {
            QuoteCommandHelper.RejectFeatureDisabled(context);
            return;
        }

        IQuoteService? service = this._quoteService
            ?? (context.Services?.GetService(typeof(IQuoteService)) as IQuoteService);
        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (service is null)
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteUnavailable", QuoteCommandHelper._fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Arguments.Count < 2 || !QuoteCommandHelper.TryParseQuoteNumber(context.Arguments[0], out int quoteNumber))
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteEditUsage", QuoteCommandHelper._fallbackEditUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        string newText = QuoteCommandHelper.ExtractRemainderAfterFirstToken(context.RawArguments);
        if (string.IsNullOrWhiteSpace(newText))
        {
            newText = string.Join(' ', context.Arguments.Skip(1)).Trim();
        }

        if (string.IsNullOrWhiteSpace(newText))
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteEditUsage", QuoteCommandHelper._fallbackEditUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        WorkspaceQuote? updated = await service
            .EditQuoteAsync(context.Invocation.WorkspaceId, quoteNumber, newText, cancellationToken)
            .ConfigureAwait(false);

        if (updated is null)
        {
            await QuoteCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "quoteNotFoundById",
                QuoteCommandHelper._fallbackNotFoundById,
                [quoteNumber.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await QuoteCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "quoteEdited",
            QuoteCommandHelper._fallbackEdited,
            [updated.QuoteNumber.ToString(CultureInfo.InvariantCulture), updated.Text],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements <c>!delquote &lt;id&gt;</c> and <c>!bot delquote &lt;id&gt;</c> (<c>bot.delquote</c>).
/// </summary>
[Command(
    "delquote",
    Aliases = ["deletequote", "removequote"],
    DefaultPermissionKey = BuiltInPermissionKeys.UiQuotesManage,
    AllowCustomOverride = true,
    Description = "Deletes a channel quote by number without renumbering remaining quotes.")]
public sealed class DelQuoteCommandHandler : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!delquote</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["delquote"];

    /// <summary>
    /// Optional quote service.
    /// </summary>
    private readonly IQuoteService? _quoteService;

    /// <summary>
    /// Optional DI scope factory for permission checks.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional explicit permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="DelQuoteCommandHandler"/> class for dependency injection.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="localizer">Optional localizer.</param>
    [ActivatorUtilitiesConstructor]
    public DelQuoteCommandHandler(
        IQuoteService? quoteService = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this(quoteService, scopeFactory, permissionService: null, localizer)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DelQuoteCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for testing.
    /// </summary>
    /// <param name="quoteService">Optional quote service.</param>
    /// <param name="scopeFactory">Optional DI scope factory.</param>
    /// <param name="permissionService">Optional direct permission service override.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal DelQuoteCommandHandler(
        IQuoteService? quoteService,
        IServiceScopeFactory? scopeFactory,
        IPermissionService? permissionService,
        IStreamActionsLocalizer? localizer = null)
    {
        this._quoteService = quoteService;
        this._scopeFactory = scopeFactory;
        this._permissionService = permissionService;
        this._localizer = localizer;
    }

    /// <inheritdoc/>
    public string CommandId => "bot.delquote";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "delquote";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.UiQuotesManage;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!await QuoteCommandHelper
            .IsQuotesFeatureEnabledAsync(context, this._permissionService, this._scopeFactory, cancellationToken)
            .ConfigureAwait(false))
        {
            QuoteCommandHelper.RejectFeatureDisabled(context);
            return;
        }

        IQuoteService? service = this._quoteService
            ?? (context.Services?.GetService(typeof(IQuoteService)) as IQuoteService);
        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (service is null)
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteUnavailable", QuoteCommandHelper._fallbackUnavailable, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Arguments.Count < 1 || !QuoteCommandHelper.TryParseQuoteNumber(context.Arguments[0], out int quoteNumber))
        {
            await QuoteCommandHelper.SendReplyAsync(context, effectiveLocalizer, "quoteDelUsage", QuoteCommandHelper._fallbackDelUsage, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        bool deleted = await service
            .DeleteQuoteAsync(context.Invocation.WorkspaceId, quoteNumber, cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            await QuoteCommandHelper.SendReplyAsync(
                context,
                effectiveLocalizer,
                "quoteNotFoundById",
                QuoteCommandHelper._fallbackNotFoundById,
                [quoteNumber.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await QuoteCommandHelper.SendReplyAsync(
            context,
            effectiveLocalizer,
            "quoteDeleted",
            QuoteCommandHelper._fallbackDeleted,
            [quoteNumber.ToString(CultureInfo.InvariantCulture)],
            cancellationToken).ConfigureAwait(false);
    }
}
