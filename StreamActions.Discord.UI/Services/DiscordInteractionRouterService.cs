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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Routes incoming Discord <c>INTERACTION_CREATE</c> payloads across autocomplete queries,
/// 3-second deferred slash commands (custom commands, Action Blocks, and scripts), role panels,
/// and interactive engagement buttons or select menus (Queue, Raffle, Poll, and Loyalty Store).
/// </summary>
public sealed partial class DiscordInteractionRouterService
{
    #region Public Constants

    /// <summary>
    /// Custom ID prefix for queue join interactions (<c>sa:queue:join[:queueId]</c>).
    /// </summary>
    public const string QueueJoinPrefix = "sa:queue:join";

    /// <summary>
    /// Custom ID prefix for queue leave interactions (<c>sa:queue:leave[:queueId]</c>).
    /// </summary>
    public const string QueueLeavePrefix = "sa:queue:leave";

    /// <summary>
    /// Custom ID prefix for raffle enter interactions (<c>sa:raffle:enter[:raffleId]</c>).
    /// </summary>
    public const string RaffleEnterPrefix = "sa:raffle:enter";

    /// <summary>
    /// Custom ID prefix for poll vote interactions (<c>sa:poll:vote[:pollId[:optionId]]</c>).
    /// </summary>
    public const string PollVotePrefix = "sa:poll:vote";

    /// <summary>
    /// Custom ID prefix for loyalty store redeem interactions (<c>sa:store:redeem[:itemSlug]</c>).
    /// </summary>
    public const string StoreRedeemPrefix = "sa:store:redeem";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Slash command sync service providing standalone command configurations.
    /// </summary>
    private readonly IDiscordSlashCommandSyncService _slashCommandSyncService;

    /// <summary>
    /// Role panel service handling self-assignable role panel components.
    /// </summary>
    private readonly DiscordRolePanelService _rolePanelService;

    /// <summary>
    /// Optional role mapping service for computing Discord user designations.
    /// </summary>
    private readonly DiscordRoleMappingService? _roleMappingService;

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IPlatformEngagementBridge"/>,
    /// <see cref="ICommandDispatcher"/>, and <see cref="IPlatformEventCoordinator"/> lazily, breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional engagement bridge handling viewer resolution and interactive queue/raffle/poll/store actions.
    /// </summary>
    private readonly IPlatformEngagementBridge? _engagementBridge;

    /// <summary>
    /// Optional command dispatcher executing workspace custom and built-in commands.
    /// </summary>
    private readonly ICommandDispatcher? _commandDispatcher;

    /// <summary>
    /// Optional platform event coordinator used to emit normalized trigger events.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Optional service scope factory for resolving session providers.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Optional autocomplete choice provider delegate for tests and extensions.
    /// </summary>
    private readonly Func<Guid, DiscordInteraction, CancellationToken, ValueTask<IReadOnlyList<DiscordApplicationCommandOptionChoice>>>? _autocompleteProvider;

    /// <summary>
    /// Optional Action Block trigger dispatcher callback for slash command triggers.
    /// </summary>
    private readonly Func<Guid, string, IReadOnlyDictionary<string, string>, CancellationToken, ValueTask<string?>>? _triggerHandler;

    /// <summary>
    /// Time provider passed to <see cref="DiscordInteractionLifecycle"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for interaction routing diagnostics.
    /// </summary>
    private readonly ILogger<DiscordInteractionRouterService> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordInteractionRouterService"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of core engagement, command, and event coordinator singletons.</param>
    /// <param name="slashCommandSyncService">The slash command sync service.</param>
    /// <param name="rolePanelService">The role panel service.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="roleMappingService">Optional role mapping service.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordInteractionRouterService(
        IServiceProvider serviceProvider,
        IDiscordSlashCommandSyncService slashCommandSyncService,
        DiscordRolePanelService rolePanelService,
        IServiceScopeFactory scopeFactory,
        DiscordRoleMappingService? roleMappingService = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordInteractionRouterService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(slashCommandSyncService);
        ArgumentNullException.ThrowIfNull(rolePanelService);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._serviceProvider = serviceProvider;
        this._slashCommandSyncService = slashCommandSyncService;
        this._rolePanelService = rolePanelService;
        this._scopeFactory = scopeFactory;
        this._roleMappingService = roleMappingService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordInteractionRouterService>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordInteractionRouterService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="slashCommandSyncService">The slash command sync service.</param>
    /// <param name="rolePanelService">The role panel service.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="roleMappingService">Optional role mapping service.</param>
    /// <param name="engagementBridge">Optional engagement bridge.</param>
    /// <param name="commandDispatcher">Optional command dispatcher.</param>
    /// <param name="eventCoordinator">Optional platform event coordinator.</param>
    /// <param name="autocompleteProvider">Optional custom autocomplete provider.</param>
    /// <param name="triggerHandler">Optional Action Block trigger handler.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordInteractionRouterService(
        IDiscordSlashCommandSyncService slashCommandSyncService,
        DiscordRolePanelService rolePanelService,
        IDiscordWorkspaceSessionProvider sessionProvider,
        DiscordRoleMappingService? roleMappingService = null,
        IPlatformEngagementBridge? engagementBridge = null,
        ICommandDispatcher? commandDispatcher = null,
        IPlatformEventCoordinator? eventCoordinator = null,
        Func<Guid, DiscordInteraction, CancellationToken, ValueTask<IReadOnlyList<DiscordApplicationCommandOptionChoice>>>? autocompleteProvider = null,
        Func<Guid, string, IReadOnlyDictionary<string, string>, CancellationToken, ValueTask<string?>>? triggerHandler = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordInteractionRouterService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(slashCommandSyncService);
        ArgumentNullException.ThrowIfNull(rolePanelService);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._slashCommandSyncService = slashCommandSyncService;
        this._rolePanelService = rolePanelService;
        this._sessionProvider = sessionProvider;
        this._roleMappingService = roleMappingService;
        this._engagementBridge = engagementBridge;
        this._commandDispatcher = commandDispatcher;
        this._eventCoordinator = eventCoordinator;
        this._autocompleteProvider = autocompleteProvider;
        this._triggerHandler = triggerHandler;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordInteractionRouterService>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Processes an incoming <see cref="DiscordInteraction"/> received from Gateway <c>INTERACTION_CREATE</c>.
    /// </summary>
    /// <param name="workspaceId">The resolved workspace identifier.</param>
    /// <param name="interaction">The incoming interaction payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Interaction failures should attempt an ephemeral error response rather than crashing the Gateway dispatch loop.")]
    public async ValueTask HandleInteractionAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interaction);

        if (workspaceId == Guid.Empty
            || string.IsNullOrWhiteSpace(interaction.Id)
            || string.IsNullOrWhiteSpace(interaction.Token)
            || string.IsNullOrWhiteSpace(interaction.ApplicationId))
        {
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            if (interaction.Type == DiscordInteraction.DiscordInteractionTypes.Ping)
            {
                await lease.InteractionsClient
                    .CreateInteractionResponseAsync(
                        interaction.Id,
                        interaction.Token,
                        new DiscordInteractionResponse { Type = DiscordInteractionResponse.DiscordInteractionCallbackTypes.Pong },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            DiscordInteractionLifecycle lifecycle = new(
                lease.InteractionsClient,
                interaction,
                lease.WorkspaceRateLimitKey,
                this._timeProvider);

            try
            {
                switch (interaction.Type)
                {
                    case DiscordInteraction.DiscordInteractionTypes.ApplicationCommandAutocomplete:
                        await this.HandleAutocompleteAsync(workspaceId, interaction, lifecycle, cancellationToken).ConfigureAwait(false);
                        break;

                    case DiscordInteraction.DiscordInteractionTypes.ApplicationCommand:
                        await this.HandleApplicationCommandAsync(workspaceId, interaction, lifecycle, cancellationToken).ConfigureAwait(false);
                        break;

                    case DiscordInteraction.DiscordInteractionTypes.MessageComponent:
                        await this.HandleMessageComponentAsync(workspaceId, interaction, lifecycle, cancellationToken).ConfigureAwait(false);
                        break;
                    case DiscordInteraction.DiscordInteractionTypes.Ping:
                        break;
                    case DiscordInteraction.DiscordInteractionTypes.ModalSubmit:
                        break;
                    case null:
                        break;
                    default:
                        await lifecycle.RespondImmediateAsync(
                            new DiscordInteractionCallbackData
                            {
                                Content = "Unsupported interaction type.",
                                Flags = DiscordMessageFlags.Ephemeral,
                            },
                            cancellationToken).ConfigureAwait(false);
                        break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogInteractionFailed(this._logger, workspaceId, interaction.Id, ex);
                await TrySendFailureReplyAsync(lifecycle, ex.Message, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Handles an <see cref="DiscordInteraction.DiscordInteractionTypes.ApplicationCommandAutocomplete"/> request.
    /// </summary>
    private async ValueTask HandleAutocompleteAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        DiscordInteractionLifecycle lifecycle,
        CancellationToken cancellationToken)
    {
        if (this._autocompleteProvider is not null)
        {
            IReadOnlyList<DiscordApplicationCommandOptionChoice> customChoices = await this._autocompleteProvider(
                workspaceId,
                interaction,
                cancellationToken).ConfigureAwait(false);
            await lifecycle.RespondAutocompleteAsync([.. customChoices.Take(25)], cancellationToken).ConfigureAwait(false);
            return;
        }

        string commandName = interaction.Data?.Name ?? string.Empty;
        (DiscordInteractionDataOption? focusedOption, _) = FindFocusedOption(interaction.Data?.Options);
        string focusedName = focusedOption?.Name ?? string.Empty;
        string prefix = ExtractOptionString(focusedOption) ?? string.Empty;

        IReadOnlyList<DiscordSlashCommandDefinition> definitions = await this._slashCommandSyncService
            .GetStandaloneCommandsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        DiscordSlashCommandDefinition? def = definitions.FirstOrDefault(d =>
            string.Equals(DiscordSlashCommandSyncService.NormalizeSlashCommandName(d.Name), commandName, StringComparison.OrdinalIgnoreCase));

        List<DiscordApplicationCommandOptionChoice> matches = [];
        if (def?.Options is not null)
        {
            DiscordSlashCommandOptionDefinition? optionDef = FindOptionDefinition(def.Options, focusedName);
            if (optionDef?.Choices is not null)
            {
                foreach (DiscordApplicationCommandOptionChoice choice in optionDef.Choices)
                {
                    if (string.IsNullOrWhiteSpace(prefix)
                        || (choice.Name?.Contains(prefix, StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        matches.Add(choice);
                    }
                }
            }
        }

        await lifecycle.RespondAutocompleteAsync([.. matches.Take(25)], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a slash command invocation by immediately deferring within the 3-second deadline and editing the original response.
    /// </summary>
    private async ValueTask HandleApplicationCommandAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        DiscordInteractionLifecycle lifecycle,
        CancellationToken cancellationToken)
    {
        string commandName = interaction.Data?.Name ?? string.Empty;
        IReadOnlyList<DiscordSlashCommandDefinition> definitions = await this._slashCommandSyncService
            .GetStandaloneCommandsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        DiscordSlashCommandDefinition? standaloneDef = definitions.FirstOrDefault(d =>
            string.Equals(DiscordSlashCommandSyncService.NormalizeSlashCommandName(d.Name), commandName, StringComparison.OrdinalIgnoreCase));

        bool isEphemeral = standaloneDef?.IsEphemeral ?? false;
        await lifecycle.DeferAsync(ephemeral: isEphemeral, cancellationToken).ConfigureAwait(false);

        Dictionary<string, string> flattenedArgs = new(StringComparer.OrdinalIgnoreCase);
        FlattenOptions(interaction.Data?.Options, flattenedArgs, out string? subcommandPath);

        string replyContent;
        if (standaloneDef is not null && !string.IsNullOrWhiteSpace(standaloneDef.ActionBlockTriggerId))
        {
            flattenedArgs["interaction_token"] = interaction.Token ?? string.Empty;
            flattenedArgs["user_id"] = interaction.Member?.User?.Id ?? interaction.User?.Id ?? string.Empty;
            flattenedArgs["channel_id"] = interaction.ChannelId ?? string.Empty;

            string? triggerOutput = await this
                .DispatchActionTriggerAsync(workspaceId, interaction, standaloneDef.ActionBlockTriggerId, flattenedArgs, cancellationToken)
                .ConfigureAwait(false);
            replyContent = !string.IsNullOrWhiteSpace(triggerOutput)
                ? triggerOutput
                : ResolveTemplate(standaloneDef.ResponseTemplate, flattenedArgs, $"Executed `/{commandName}`.");
        }
        else if (standaloneDef is not null && !string.IsNullOrWhiteSpace(standaloneDef.ResponseTemplate))
        {
            replyContent = ResolveTemplate(standaloneDef.ResponseTemplate, flattenedArgs, $"Executed `/{commandName}`.");
        }
        else if ((this._commandDispatcher ?? this._serviceProvider?.GetService<ICommandDispatcher>()) is { } commandDispatcher)
        {
            PlatformUserDesignations designations = await this
                .ResolveDesignationsAsync(workspaceId, interaction, cancellationToken)
                .ConfigureAwait(false);

            DiscordUser? discordUser = interaction.Member?.User ?? interaction.User;
            string userId = discordUser?.Id ?? string.Empty;
            string username = discordUser?.Username ?? userId;
            string displayName = interaction.Member?.Nick ?? discordUser?.GlobalName ?? username;

            string rawArgs = flattenedArgs.TryGetValue("args", out string? explicitArgs)
                ? explicitArgs
                : string.Join(' ', flattenedArgs.Values.Where(static v => !string.IsNullOrWhiteSpace(v)));

            IReadOnlyList<string> argsList = string.IsNullOrWhiteSpace(rawArgs)
                ? []
                : rawArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            ChatUser sender = new(_discordPlatformId, userId, username, displayName, designations);
            ChatChannel channel = new(workspaceId, _discordPlatformId, interaction.ChannelId ?? string.Empty, interaction.Channel?.Name ?? "discord");
            ChatCommand invocation = new(
                WorkspaceId: workspaceId,
                PlatformId: _discordPlatformId,
                MessageId: interaction.Id ?? string.Empty,
                Sender: sender,
                Channel: channel,
                RawText: string.IsNullOrWhiteSpace(rawArgs) ? $"/{commandName}" : $"/{commandName} {rawArgs}",
                ReceivedAtUtc: this._timeProvider.GetUtcNow(),
                Prefix: "/",
                Trigger: commandName,
                Arguments: argsList,
                RawArguments: rawArgs);

            CommandDispatchResult dispatchResult = await commandDispatcher
                .DispatchAsync(invocation, cancellationToken)
                .ConfigureAwait(false);

            replyContent = dispatchResult.Executed
                ? $"Executed `/{commandName}`."
                : dispatchResult.Matched
                    ? dispatchResult.FailureReason ?? $"Command `/{commandName}` could not be executed ({dispatchResult.Status})."
                    : $"Command `/{commandName}` did not match an active handler.";
        }
        else
        {
            string suffix = string.IsNullOrWhiteSpace(subcommandPath) ? string.Empty : $" ({subcommandPath})";
            replyContent = $"Processed `/{commandName}`{suffix}.";
        }

        _ = await lifecycle.EditOriginalAsync(
            new DiscordEditWebhookMessageRequest { Content = replyContent },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a button or select-menu component interaction (role panels and engagement actions).
    /// </summary>
    private async ValueTask HandleMessageComponentAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        DiscordInteractionLifecycle lifecycle,
        CancellationToken cancellationToken)
    {
        if (await this._rolePanelService
            .TryHandleComponentInteractionAsync(workspaceId, interaction, lifecycle, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        string customId = interaction.Data?.CustomId ?? string.Empty;
        DiscordUser? user = interaction.Member?.User ?? interaction.User;
        string userId = user?.Id ?? string.Empty;
        string username = user?.Username ?? userId;
        string displayName = interaction.Member?.Nick ?? user?.GlobalName ?? username;

        IPlatformEngagementBridge? engagementBridge = this._engagementBridge
            ?? this._serviceProvider?.GetService<IPlatformEngagementBridge>();
        if (engagementBridge is null || string.IsNullOrWhiteSpace(userId))
        {
            await lifecycle.RespondImmediateAsync(
                new DiscordInteractionCallbackData
                {
                    Content = "Interactive engagement actions are not available right now.",
                    Flags = DiscordMessageFlags.Ephemeral,
                },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        // Verify viewer identity linkage before executing engagement mutations.
        Guid? viewerProfileId = await engagementBridge
            .ResolveViewerProfileIdAsync(workspaceId, _discordPlatformId, userId, cancellationToken)
            .ConfigureAwait(false);

        if (viewerProfileId is null)
        {
            await lifecycle.RespondImmediateAsync(
                new DiscordInteractionCallbackData
                {
                    Content = "Please link your Discord account on the workspace public portal before using interactive engagement actions.",
                    Flags = DiscordMessageFlags.Ephemeral,
                },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        PlatformUserDesignations designations = await this
            .ResolveDesignationsAsync(workspaceId, interaction, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyCollection<string>? discordRoles = interaction.Member?.Roles;

        await lifecycle.DeferUpdateAsync(cancellationToken).ConfigureAwait(false);

        PlatformEngagementActionResult result;
        string updatedTitle;

        if (customId.StartsWith(QueueJoinPrefix, StringComparison.OrdinalIgnoreCase))
        {
            Guid? queueId = TryParseTrailingGuid(customId, QueueJoinPrefix);
            result = await engagementBridge
                .JoinQueueAsync(workspaceId, _discordPlatformId, userId, displayName, queueId, note: null, designations, discordRoles, cancellationToken)
                .ConfigureAwait(false);
            updatedTitle = "Viewer Queue";
        }
        else if (customId.StartsWith(QueueLeavePrefix, StringComparison.OrdinalIgnoreCase))
        {
            Guid? queueId = TryParseTrailingGuid(customId, QueueLeavePrefix);
            result = await engagementBridge
                .LeaveQueueAsync(workspaceId, _discordPlatformId, userId, queueId, cancellationToken)
                .ConfigureAwait(false);
            updatedTitle = "Viewer Queue";
        }
        else if (customId.StartsWith(RaffleEnterPrefix, StringComparison.OrdinalIgnoreCase))
        {
            Guid? raffleId = TryParseTrailingGuid(customId, RaffleEnterPrefix);
            result = await engagementBridge
                .EnterRaffleAsync(workspaceId, _discordPlatformId, userId, displayName, raffleId, requestedEntries: 1, designations, discordRoles, cancellationToken)
                .ConfigureAwait(false);
            updatedTitle = "Raffle";
        }
        else if (customId.StartsWith(PollVotePrefix, StringComparison.OrdinalIgnoreCase))
        {
            (Guid? pollId, Guid? optionId, string? inputText) = ParsePollVoteArgs(customId, interaction.Data?.Values);
            IReadOnlyList<Guid>? optionIds = optionId.HasValue ? [optionId.Value] : null;
            result = await engagementBridge
                .CastPollVoteAsync(workspaceId, _discordPlatformId, userId, displayName, pollId, optionIds, inputText, designations, discordRoles, cancellationToken)
                .ConfigureAwait(false);
            updatedTitle = "Poll";
        }
        else if (customId.StartsWith(StoreRedeemPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string slug = ExtractTrailingSegment(customId, StoreRedeemPrefix)
                ?? (interaction.Data?.Values is { Count: > 0 } ? interaction.Data.Values[0] : null)
                ?? string.Empty;
            result = await engagementBridge
                .RedeemLoyaltyStoreItemAsync(
                    workspaceId,
                    _discordPlatformId,
                    userId,
                    username,
                    displayName,
                    slug,
                    userInput: null,
                    channelId: interaction.ChannelId,
                    channelName: interaction.Channel?.Name,
                    designations: designations,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            updatedTitle = "Loyalty Store";
        }
        else
        {
            _ = await lifecycle.SendFollowupAsync(
                new DiscordExecuteWebhookRequest
                {
                    Content = "Unknown interactive component action.",
                    Flags = DiscordMessageFlags.Ephemeral,
                },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (result.Succeeded)
        {
            DiscordEmbed existing = interaction.Message?.Embeds is { Count: > 0 } existingEmbeds
                ? existingEmbeds[0]
                : new DiscordEmbed { Title = updatedTitle };
            DiscordEmbed updatedEmbed = existing with
            {
                Footer = new DiscordEmbedFooter
                {
                    Text = $"Last action by {displayName}: {result.Message ?? "Completed"}",
                },
                Timestamp = this._timeProvider.GetUtcNow(),
            };

            _ = await lifecycle.EditOriginalAsync(
                new DiscordEditWebhookMessageRequest
                {
                    Embeds = [updatedEmbed],
                },
                cancellationToken).ConfigureAwait(false);
        }

        string ephemeralText = result.Succeeded
            ? (result.Message ?? "Action completed.")
            : (result.FailureReason ?? result.Message ?? "Action could not be completed.");

        _ = await lifecycle.SendFollowupAsync(
            new DiscordExecuteWebhookRequest
            {
                Content = ephemeralText,
                Flags = DiscordMessageFlags.Ephemeral,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Computes <see cref="PlatformUserDesignations"/> for the invoking Discord member.
    /// </summary>
    private async ValueTask<PlatformUserDesignations> ResolveDesignationsAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        CancellationToken cancellationToken)
    {
        if (this._roleMappingService is null)
        {
            return PlatformUserDesignations.Everyone;
        }

        DiscordRoleMappingConfig config = await this._roleMappingService
            .GetConfigAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return DiscordRoleMappingService.MapToDesignations(
            config,
            interaction.Member?.Roles,
            interaction.Member?.Permissions ?? DiscordPermissions.None,
            isGuildOwner: false);
    }

    /// <summary>
    /// Dispatches a normalized trigger event when configured on a standalone slash command.
    /// </summary>
    private async ValueTask<string?> DispatchActionTriggerAsync(
        Guid workspaceId,
        DiscordInteraction interaction,
        string triggerId,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken)
    {
        if (this._triggerHandler is not null)
        {
            return await this._triggerHandler(workspaceId, triggerId, payload, cancellationToken).ConfigureAwait(false);
        }

        IPlatformEventCoordinator? eventCoordinator = this._eventCoordinator
            ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();
        if (eventCoordinator is not null)
        {
            DiscordUser? actor = interaction.Member?.User ?? interaction.User;
            NormalizedPlatformEvent normalized = new(
                WorkspaceId: workspaceId,
                PlatformId: _discordPlatformId,
                PlatformOrigin: PlatformEventOrigin.Primary,
                ChannelId: interaction.ChannelId ?? string.Empty,
                ChannelLogin: interaction.Channel?.Name ?? "discord",
                MessageId: interaction.Id ?? Guid.NewGuid().ToString("N"),
                EventType: triggerId,
                ActorUserId: actor?.Id,
                ActorLogin: actor?.Username,
                ActorDisplayName: interaction.Member?.Nick ?? actor?.GlobalName ?? actor?.Username,
                OccurredAtUtc: this._timeProvider.GetUtcNow(),
                Metadata: payload);

            _ = await eventCoordinator.ProcessEventAsync(normalized, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Acquires a <see cref="DiscordWorkspaceSessionLease"/> for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<DiscordWorkspaceSessionLease?> AcquireLeaseAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            return await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IDiscordWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            return provider is not null
                ? await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                : null;
        }
    }

    /// <summary>
    /// Attempts to deliver an ephemeral error response when interaction handling fails.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fallback error reporting must never throw.")]
    private static async ValueTask TrySendFailureReplyAsync(
        DiscordInteractionLifecycle lifecycle,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            string message = $"Failed to process interaction: {errorMessage}";
            if (lifecycle.HasAcknowledged)
            {
                _ = await lifecycle.SendFollowupAsync(
                    new DiscordExecuteWebhookRequest
                    {
                        Content = message,
                        Flags = DiscordMessageFlags.Ephemeral,
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            else if (!lifecycle.IsAckDeadlineExceeded)
            {
                await lifecycle.RespondImmediateAsync(
                    new DiscordInteractionCallbackData
                    {
                        Content = message,
                        Flags = DiscordMessageFlags.Ephemeral,
                    },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore secondary failures during error reply.
        }
    }

    /// <summary>
    /// Recursively finds the currently focused option in an autocomplete interaction payload.
    /// </summary>
    private static (DiscordInteractionDataOption? Focused, string? Subcommand) FindFocusedOption(
        IReadOnlyList<DiscordInteractionDataOption>? options)
    {
        if (options is null)
        {
            return (null, null);
        }

        foreach (DiscordInteractionDataOption option in options)
        {
            if (option.Focused == true)
            {
                return (option, null);
            }

            if (option.Options is { Count: > 0 })
            {
                (DiscordInteractionDataOption? nestedFocused, string? nestedSub) = FindFocusedOption(option.Options);
                if (nestedFocused is not null)
                {
                    return (nestedFocused, nestedSub ?? option.Name);
                }
            }
        }

        return (null, null);
    }

    /// <summary>
    /// Recursively finds an option definition by name across nested subcommands and groups.
    /// </summary>
    private static DiscordSlashCommandOptionDefinition? FindOptionDefinition(
        IReadOnlyList<DiscordSlashCommandOptionDefinition> options,
        string name)
    {
        foreach (DiscordSlashCommandOptionDefinition option in options)
        {
            if (string.Equals(option.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return option;
            }

            if (option.NestedOptions is { Count: > 0 })
            {
                DiscordSlashCommandOptionDefinition? nested = FindOptionDefinition(option.NestedOptions, name);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Flattens slash command options and subcommands into a dictionary for template substitution.
    /// </summary>
    private static void FlattenOptions(
        IReadOnlyList<DiscordInteractionDataOption>? options,
        Dictionary<string, string> destination,
        out string? subcommandPath)
    {
        List<string> subcommands = [];
        FlattenOptionsCore(options, destination, subcommands);
        subcommandPath = subcommands.Count > 0 ? string.Join(' ', subcommands) : null;
    }

    /// <summary>
    /// Recursive helper for <see cref="FlattenOptions"/>.
    /// </summary>
    private static void FlattenOptionsCore(
        IReadOnlyList<DiscordInteractionDataOption>? options,
        Dictionary<string, string> destination,
        List<string> subcommands)
    {
        if (options is null)
        {
            return;
        }

        foreach (DiscordInteractionDataOption option in options)
        {
            if (option.Options is { Count: > 0 })
            {
                if (!string.IsNullOrWhiteSpace(option.Name))
                {
                    subcommands.Add(option.Name);
                }

                FlattenOptionsCore(option.Options, destination, subcommands);
            }
            else if (!string.IsNullOrWhiteSpace(option.Name))
            {
                destination[option.Name] = ExtractOptionString(option) ?? string.Empty;
            }
        }
    }

    /// <summary>
    /// Extracts an invariant string representation of a <see cref="DiscordInteractionDataOption"/>'s JSON value.
    /// </summary>
    private static string? ExtractOptionString(DiscordInteractionDataOption? option) => option?.Value is not JsonElement elem
            ? null
            : elem.ValueKind switch
            {
                JsonValueKind.String => elem.GetString(),
                JsonValueKind.Number => elem.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Undefined => throw new NotImplementedException(),
                JsonValueKind.Object => throw new NotImplementedException(),
                JsonValueKind.Array => throw new NotImplementedException(),
                JsonValueKind.Null => throw new NotImplementedException(),
                _ => elem.GetRawText(),
            };

    /// <summary>
    /// Substitutes <c>{key}</c> placeholders in a standalone command response template.
    /// </summary>
    private static string ResolveTemplate(
        string? template,
        IReadOnlyDictionary<string, string> variables,
        string fallback)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return fallback;
        }

        string resolved = template;
        foreach ((string key, string value) in variables)
        {
            resolved = resolved.Replace($"{{{key}}}", value, StringComparison.OrdinalIgnoreCase);
        }

        return resolved;
    }

    /// <summary>
    /// Extracts an optional trailing segment after <paramref name="prefix"/> and a colon separator.
    /// </summary>
    private static string? ExtractTrailingSegment(string customId, string prefix)
    {
        if (customId.Length <= prefix.Length + 1 || customId[prefix.Length] != ':')
        {
            return null;
        }

        string value = customId[(prefix.Length + 1)..].Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>
    /// Parses an optional trailing <see cref="Guid"/> after <paramref name="prefix"/>.
    /// </summary>
    private static Guid? TryParseTrailingGuid(string customId, string prefix)
    {
        string? segment = ExtractTrailingSegment(customId, prefix);
        return Guid.TryParse(segment, out Guid parsed) ? parsed : null;
    }

    /// <summary>
    /// Parses poll vote arguments from custom ID (<c>sa:poll:vote[:pollId[:optionId]]</c>) and optional select menu values.
    /// </summary>
    private static (Guid? PollId, Guid? OptionId, string? InputText) ParsePollVoteArgs(
        string customId,
        IReadOnlyList<string>? selectValues)
    {
        string? trailing = ExtractTrailingSegment(customId, PollVotePrefix);
        Guid? pollId = null;
        Guid? optionId = null;
        string? inputText = null;

        if (!string.IsNullOrWhiteSpace(trailing))
        {
            string[] parts = trailing.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 1 && Guid.TryParse(parts[0], out Guid parsedPoll))
            {
                pollId = parsedPoll;
            }
            else if (parts.Length >= 1)
            {
                inputText = parts[0];
            }

            if (parts.Length >= 2)
            {
                if (Guid.TryParse(parts[1], out Guid parsedOption))
                {
                    optionId = parsedOption;
                }
                else
                {
                    inputText = parts[1];
                }
            }
        }

        if (!optionId.HasValue && selectValues is { Count: > 0 })
        {
            string first = selectValues[0];
            if (Guid.TryParse(first, out Guid selectedGuid))
            {
                optionId = selectedGuid;
            }
            else if (!string.IsNullOrWhiteSpace(first))
            {
                inputText = first;
            }
        }

        return (pollId, optionId, inputText);
    }

    #endregion Private Methods

    #region Logging

    /// <summary>
    /// Logs a warning when processing an incoming Discord interaction fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="interactionId">The interaction snowflake ID.</param>
    /// <param name="exception">The exception thrown.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed processing Discord interaction {InteractionId} for workspace {WorkspaceId}.")]
    private static partial void LogInteractionFailed(ILogger logger, Guid workspaceId, string interactionId, Exception exception);

    #endregion Logging
}
