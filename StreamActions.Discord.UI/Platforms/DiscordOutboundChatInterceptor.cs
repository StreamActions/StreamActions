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
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Discord.UI.Platforms;

/// <summary>
/// Intercepts Discord-targeted outbound chat messages to convert safe <c>/me &lt;message&gt;</c> commands into
/// Discord italic formatting (<c>*&lt;message&gt;*</c>) and redirect authorized Action Block moderation and role
/// slash commands to Discord REST APIs.
/// </summary>
public sealed partial class DiscordOutboundChatInterceptor : IOutboundChatInterceptor
{
    #region Public Constants

    /// <summary>
    /// Stable identifier reported on <see cref="OutboundChatInterceptionResult.InterceptorId"/>.
    /// </summary>
    public const string InterceptorIdentifier = "discord.outbound_chat_interceptor";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Default timeout duration in seconds when omitted from <c>/timeout</c>.
    /// </summary>
    private const int _defaultTimeoutSeconds = 300;

    /// <summary>
    /// Maximum Discord communication timeout duration in seconds (28 days).
    /// </summary>
    private const int _maxTimeoutSeconds = 2_419_200;

    /// <summary>
    /// Maximum Discord channel slowmode duration in seconds (6 hours).
    /// </summary>
    private const int _maxSlowmodeSeconds = 21_600;

    /// <summary>
    /// Metadata table mapping privileged Discord slash commands to their required permission and execution behavior.
    /// </summary>
    private static readonly FrozenDictionary<string, PrivilegedCommandSpec> _privilegedCommands =
        new Dictionary<string, PrivilegedCommandSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["/timeout"] = new(PrivilegedCommandKind.Timeout, DiscordActionPermissions.Timeout),
            ["/ban"] = new(PrivilegedCommandKind.Ban, DiscordActionPermissions.Ban),
            ["/unban"] = new(PrivilegedCommandKind.Unban, DiscordActionPermissions.Unban),
            ["/kick"] = new(PrivilegedCommandKind.Kick, DiscordActionPermissions.Kick),
            ["/purge"] = new(PrivilegedCommandKind.Purge, DiscordActionPermissions.Purge),
            ["/slowmode"] = new(PrivilegedCommandKind.Slowmode, DiscordActionPermissions.Slowmode),
            ["/role"] = new(PrivilegedCommandKind.Role, DiscordActionPermissions.AddRole),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional service scope factory used by the singleton instance to resolve scoped services.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Optional direct permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Time provider used to compute timeout expiration timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for slash-command interception and Discord API redirection diagnostics.
    /// </summary>
    private readonly ILogger<DiscordOutboundChatInterceptor> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordOutboundChatInterceptor"/> class using <see cref="IServiceScopeFactory"/>.
    /// </summary>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordOutboundChatInterceptor(
        IServiceScopeFactory scopeFactory,
        TimeProvider? timeProvider = null,
        ILogger<DiscordOutboundChatInterceptor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordOutboundChatInterceptor>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordOutboundChatInterceptor"/> class with explicit test doubles.
    /// </summary>
    /// <param name="sessionProvider">The workspace Discord session provider.</param>
    /// <param name="permissionService">Optional permission evaluation service.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal DiscordOutboundChatInterceptor(
        IDiscordWorkspaceSessionProvider sessionProvider,
        IPermissionService? permissionService = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordOutboundChatInterceptor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._permissionService = permissionService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordOutboundChatInterceptor>.Instance;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _discordPlatformId;

    /// <inheritdoc/>
    public int Order => 0;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Discord API redirect failures must be converted into structured Reject results rather than crashing the outbound dispatcher.")]
    public async ValueTask<OutboundChatInterceptionResult> InterceptAsync(
        OutboundChatInterceptionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(context.Message))
        {
            return OutboundChatInterceptionResult.Allow();
        }

        string trimmed = context.Message.Trim();
        if (!trimmed.StartsWith('/'))
        {
            return OutboundChatInterceptionResult.Allow();
        }

        SplitCommand(trimmed, out string command, out string argsText);

        if (string.Equals(command, "/me", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(argsText))
            {
                return OutboundChatInterceptionResult.Allow();
            }

            string formatted = $"*{argsText.Trim()}*";
            return OutboundChatInterceptionResult.Modify(
                formatted,
                summary: "Converted '/me' to Discord italic text '*<message>*'.",
                interceptorId: InterceptorIdentifier);
        }

        if (!_privilegedCommands.TryGetValue(command, out PrivilegedCommandSpec? spec))
        {
            return OutboundChatInterceptionResult.Allow();
        }

        // Gate 1: Simulcast protection — refuse privileged Discord commands during multi-platform simulcast unless targeted solely to Discord.
        if (context.IsSimulcasting && !context.IsSinglePlatformTarget)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged Discord command '{command}' during simulcast; target scope must target Discord alone.",
                InterceptorIdentifier);
        }

        // Gate 2: Source gate — only Action Block flows may trigger privileged Discord REST slash-command redirects.
        if (context.OriginalMessage.Source != OutboundChatMessageSource.ActionBlock)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged Discord command '{command}' from non-ActionBlock source '{context.OriginalMessage.Source}'.",
                InterceptorIdentifier);
        }

        // Gate 3: Argument validation.
        if (!TryParseCommandArguments(spec.Kind, command, argsText, out ParsedCommandArgs? parsedArgs, out string? validationError))
        {
            return OutboundChatInterceptionResult.Reject(validationError, InterceptorIdentifier);
        }

        string requiredPermissionKey = parsedArgs.EffectivePermissionKey ?? spec.RequiredPermissionKey;

        // Gate 4: Privilege gate — require triggering actor and evaluate permission via IPermissionService.
        if (context.OriginalMessage.TriggeringActor is not { } actor)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged Discord command '{command}' because no triggering actor identity was provided.",
                InterceptorIdentifier);
        }

        (bool isAuthorized, string? denyReason) = await this.EvaluatePrivilegeAsync(
            context,
            actor,
            requiredPermissionKey,
            command,
            cancellationToken).ConfigureAwait(false);

        if (!isAuthorized)
        {
            return OutboundChatInterceptionResult.Reject(
                denyReason ?? $"Actor '{actor.Username}' is not authorized to execute '{command}' ({requiredPermissionKey}).",
                InterceptorIdentifier);
        }

        // Gate 5: DryRun gate — preview without acquiring a session or issuing any HTTP calls.
        if (context.IsDryRun)
        {
            return OutboundChatInterceptionResult.Cancel(
                $"[DryRun] Would redirect '{command}' to Discord REST API ({parsedArgs.Summary}) [permission: {requiredPermissionKey}]",
                InterceptorIdentifier);
        }

        // Gate 6: Live execution via Discord REST API.
        AcquiredSession acquired = await this.AcquireSessionAsync(context.WorkspaceId, context.Services, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease || string.IsNullOrWhiteSpace(lease.GuildId))
            {
                LogMissingSession(this._logger, context.WorkspaceId, command);
                return OutboundChatInterceptionResult.Reject(
                    $"Discord session lease or guild binding is unavailable for workspace {context.WorkspaceId} to execute '{command}'.",
                    InterceptorIdentifier);
            }

            try
            {
                await ExecuteDiscordCommandAsync(lease, context.TargetChannelId, spec.Kind, parsedArgs, this._timeProvider, cancellationToken)
                    .ConfigureAwait(false);

                LogApiRedirectSucceeded(this._logger, context.WorkspaceId, command, parsedArgs.Summary, requiredPermissionKey);
                return OutboundChatInterceptionResult.Cancel(
                    $"Redirected '{command}' to Discord REST API ({parsedArgs.Summary}).",
                    InterceptorIdentifier);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogApiRedirectFailed(this._logger, context.WorkspaceId, command, ex);
                return OutboundChatInterceptionResult.Reject(
                    $"Discord REST API redirect for '{command}' failed: {ex.Message}",
                    InterceptorIdentifier);
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Evaluates whether <paramref name="actor"/> holds <paramref name="requiredPermissionKey"/>.
    /// </summary>
    private async ValueTask<(bool IsAuthorized, string? DenyReason)> EvaluatePrivilegeAsync(
        OutboundChatInterceptionContext context,
        PlatformUserIdentity actor,
        string requiredPermissionKey,
        string command,
        CancellationToken cancellationToken)
    {
        IPermissionService? permissionService = this._permissionService
            ?? context.Services?.GetService<IPermissionService>();

        AsyncServiceScope? tempScope = null;
        try
        {
            if (permissionService is null && this._scopeFactory is not null)
            {
                tempScope = this._scopeFactory.CreateAsyncScope();
                permissionService = tempScope.Value.ServiceProvider.GetService<IPermissionService>();
            }

            if (permissionService is not null)
            {
                PermissionEvaluationResult evaluation = await permissionService
                    .EvaluateAsync(context.WorkspaceId, actor, requiredPermissionKey, cancellationToken)
                    .ConfigureAwait(false);

                return evaluation.IsAllowed
                    ? (true, null)
                    : (false, $"Actor '{actor.Username}' lacks permission '{requiredPermissionKey}' for '{command}': {(string.IsNullOrWhiteSpace(evaluation.Reason) ? "Denied" : evaluation.Reason)}.");
            }

            bool hasDesignation = (actor.Designations & (PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator)) != 0;
            return hasDesignation
                ? (true, null)
                : (false, $"Actor '{actor.Username}' lacks required role designation for '{command}' (permission: {requiredPermissionKey}).");
        }
        finally
        {
            if (tempScope.HasValue)
            {
                await tempScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Executes the validated Discord REST API request for <paramref name="kind"/>.
    /// </summary>
    private static async ValueTask ExecuteDiscordCommandAsync(
        DiscordWorkspaceSessionLease lease,
        string targetChannelId,
        PrivilegedCommandKind kind,
        ParsedCommandArgs args,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case PrivilegedCommandKind.Timeout:
                {
                    DateTimeOffset until = timeProvider.GetUtcNow().AddSeconds(args.IntValue ?? _defaultTimeoutSeconds);
                    _ = await lease.RestClient
                        .TimeoutGuildMemberAsync(lease.GuildId, args.TargetId, until, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

            case PrivilegedCommandKind.Ban:
                await lease.RestClient
                    .BanGuildMemberAsync(lease.GuildId, args.TargetId, args.IntValue, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case PrivilegedCommandKind.Unban:
                await lease.RestClient
                    .UnbanGuildMemberAsync(lease.GuildId, args.TargetId, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case PrivilegedCommandKind.Kick:
                await lease.RestClient
                    .KickGuildMemberAsync(lease.GuildId, args.TargetId, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case PrivilegedCommandKind.Purge:
                {
                    if (string.IsNullOrWhiteSpace(targetChannelId) || !DiscordSnowflake.IsValid(targetChannelId))
                    {
                        throw new InvalidOperationException("A valid Discord target channelId is required for '/purge'.");
                    }

                    if (args.MessageIds.Count == 1)
                    {
                        await lease.RestClient
                            .DeleteMessageAsync(targetChannelId, args.MessageIds[0], args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await lease.RestClient
                            .BulkDeleteMessagesAsync(targetChannelId, args.MessageIds, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;
                }

            case PrivilegedCommandKind.Slowmode:
                if (string.IsNullOrWhiteSpace(targetChannelId) || !DiscordSnowflake.IsValid(targetChannelId))
                {
                    throw new InvalidOperationException("A valid Discord target channelId is required for '/slowmode'.");
                }

                _ = await lease.RestClient
                    .SetChannelSlowmodeAsync(targetChannelId, args.IntValue ?? 0, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case PrivilegedCommandKind.Role:
                if (args.IsRoleAdd)
                {
                    await lease.RestClient
                        .AddGuildMemberRoleAsync(lease.GuildId, args.TargetId, args.SecondaryId!, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await lease.RestClient
                        .RemoveGuildMemberRoleAsync(lease.GuildId, args.TargetId, args.SecondaryId!, args.Reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported Discord slash command.");
        }
    }

    /// <summary>
    /// Acquires a <see cref="DiscordWorkspaceSessionLease"/> from the explicit provider, request scope, or singleton scope factory.
    /// </summary>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        IServiceProvider? services,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            DiscordWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        IDiscordWorkspaceSessionProvider? scopedProvider = services?.GetService<IDiscordWorkspaceSessionProvider>();
        if (scopedProvider is not null)
        {
            DiscordWorkspaceSessionLease? lease = await scopedProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, lease);
        }

        if (this._scopeFactory is null)
        {
            return default;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        try
        {
            IDiscordWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            DiscordWorkspaceSessionLease? lease = await provider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (lease is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Splits a trimmed slash-command message into its command token and remaining argument text.
    /// </summary>
    private static void SplitCommand(string trimmedMessage, out string command, out string argsText)
    {
        int spaceIndex = trimmedMessage.IndexOf(' ', StringComparison.Ordinal);
        if (spaceIndex < 0)
        {
            command = trimmedMessage;
            argsText = string.Empty;
            return;
        }

        command = trimmedMessage[..spaceIndex];
        argsText = trimmedMessage[(spaceIndex + 1)..].Trim();
    }

    /// <summary>
    /// Parses and validates arguments for a privileged Discord slash command.
    /// </summary>
    private static bool TryParseCommandArguments(
        PrivilegedCommandKind kind,
        string command,
        string argsText,
        [NotNullWhen(true)] out ParsedCommandArgs? parsed,
        [NotNullWhen(false)] out string? error)
    {
        string[] tokens = string.IsNullOrWhiteSpace(argsText)
            ? []
            : argsText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        switch (kind)
        {
            case PrivilegedCommandKind.Timeout:
                {
                    if (tokens.Length == 0 || !DiscordSnowflake.IsValid(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a valid target Discord user snowflake ID.";
                        return false;
                    }

                    int durationSeconds = _defaultTimeoutSeconds;
                    int reasonStartIndex = 1;
                    if (tokens.Length >= 2 && int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDuration))
                    {
                        if (parsedDuration <= 0)
                        {
                            parsed = null;
                            error = $"Command '{command}' requires a positive integer duration in seconds.";
                            return false;
                        }

                        durationSeconds = Math.Min(parsedDuration, _maxTimeoutSeconds);
                        reasonStartIndex = 2;
                    }

                    string? reason = tokens.Length > reasonStartIndex ? string.Join(' ', tokens[reasonStartIndex..]) : null;
                    parsed = new ParsedCommandArgs(
                        TargetId: tokens[0],
                        SecondaryId: null,
                        IntValue: durationSeconds,
                        Reason: reason,
                        MessageIds: [],
                        IsRoleAdd: false,
                        EffectivePermissionKey: null,
                        Summary: $"timeout userId='{tokens[0]}' duration={durationSeconds}s");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Ban:
                {
                    if (tokens.Length == 0 || !DiscordSnowflake.IsValid(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a valid target Discord user snowflake ID.";
                        return false;
                    }

                    int? deleteSeconds = null;
                    int reasonStartIndex = 1;
                    if (tokens.Length >= 2 && int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDeleteSeconds))
                    {
                        if (parsedDeleteSeconds is < 0 or > 604_800)
                        {
                            parsed = null;
                            error = $"Command '{command}' deleteMessageSeconds must be between 0 and 604800.";
                            return false;
                        }

                        deleteSeconds = parsedDeleteSeconds;
                        reasonStartIndex = 2;
                    }

                    string? reason = tokens.Length > reasonStartIndex ? string.Join(' ', tokens[reasonStartIndex..]) : null;
                    parsed = new ParsedCommandArgs(
                        TargetId: tokens[0],
                        SecondaryId: null,
                        IntValue: deleteSeconds,
                        Reason: reason,
                        MessageIds: [],
                        IsRoleAdd: false,
                        EffectivePermissionKey: null,
                        Summary: $"ban userId='{tokens[0]}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Unban:
                {
                    if (tokens.Length == 0 || !DiscordSnowflake.IsValid(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a valid target Discord user snowflake ID.";
                        return false;
                    }

                    string? reason = tokens.Length > 1 ? string.Join(' ', tokens[1..]) : null;
                    parsed = new ParsedCommandArgs(
                        TargetId: tokens[0],
                        SecondaryId: null,
                        IntValue: null,
                        Reason: reason,
                        MessageIds: [],
                        IsRoleAdd: false,
                        EffectivePermissionKey: null,
                        Summary: $"unban userId='{tokens[0]}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Kick:
                {
                    if (tokens.Length == 0 || !DiscordSnowflake.IsValid(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a valid target Discord user snowflake ID.";
                        return false;
                    }

                    string? reason = tokens.Length > 1 ? string.Join(' ', tokens[1..]) : null;
                    parsed = new ParsedCommandArgs(
                        TargetId: tokens[0],
                        SecondaryId: null,
                        IntValue: null,
                        Reason: reason,
                        MessageIds: [],
                        IsRoleAdd: false,
                        EffectivePermissionKey: null,
                        Summary: $"kick userId='{tokens[0]}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Purge:
                {
                    if (tokens.Length == 0 || tokens.Length > 100 || !tokens.All(DiscordSnowflake.IsValid))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires between 1 and 100 valid Discord message snowflake IDs.";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(
                        TargetId: string.Empty,
                        SecondaryId: null,
                        IntValue: tokens.Length,
                        Reason: null,
                        MessageIds: tokens,
                        IsRoleAdd: false,
                        EffectivePermissionKey: null,
                        Summary: $"purge count={tokens.Length}");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Slowmode:
                {
                    if (tokens.Length == 0
                        || !int.TryParse(tokens[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds)
                        || seconds is < 0 or > _maxSlowmodeSeconds)
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a slowmode duration in seconds between 0 and {_maxSlowmodeSeconds}.";
                        return false;
                    }

                    string? reason = tokens.Length > 1 ? string.Join(' ', tokens[1..]) : null;
                    parsed = new ParsedCommandArgs(
                        TargetId: string.Empty,
                        SecondaryId: null,
                        IntValue: seconds,
                        Reason: reason,
                        MessageIds: [],
                        IsRoleAdd: false,
                        EffectivePermissionKey: null,
                        Summary: $"slowmode seconds={seconds}");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Role:
                {
                    if (tokens.Length < 3)
                    {
                        parsed = null;
                        error = $"Command '{command}' requires 'add|remove <userId> <roleId>'.";
                        return false;
                    }

                    bool isAdd;
                    if (string.Equals(tokens[0], "add", StringComparison.OrdinalIgnoreCase))
                    {
                        isAdd = true;
                    }
                    else if (string.Equals(tokens[0], "remove", StringComparison.OrdinalIgnoreCase))
                    {
                        isAdd = false;
                    }
                    else
                    {
                        parsed = null;
                        error = $"Command '{command}' subcommand must be 'add' or 'remove'.";
                        return false;
                    }

                    if (!DiscordSnowflake.IsValid(tokens[1]) || !DiscordSnowflake.IsValid(tokens[2]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires valid Discord userId and roleId snowflakes.";
                        return false;
                    }

                    string? reason = tokens.Length > 3 ? string.Join(' ', tokens[3..]) : null;
                    string permKey = isAdd ? DiscordActionPermissions.AddRole : DiscordActionPermissions.RemoveRole;
                    parsed = new ParsedCommandArgs(
                        TargetId: tokens[1],
                        SecondaryId: tokens[2],
                        IntValue: null,
                        Reason: reason,
                        MessageIds: [],
                        IsRoleAdd: isAdd,
                        EffectivePermissionKey: permKey,
                        Summary: $"role {(isAdd ? "add" : "remove")} userId='{tokens[1]}' roleId='{tokens[2]}'");
                    error = null;
                    return true;
                }

            default:
                parsed = null;
                error = $"Unsupported Discord command '{command}'.";
                return false;
        }
    }

    /// <summary>
    /// Logs a warning when no Discord session lease is available to execute a slash command.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Discord session lease is unavailable for workspace {WorkspaceId} while executing '{Command}'.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId, string command);

    /// <summary>
    /// Logs when a privileged Action Block slash command is redirected to Discord REST APIs.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "Redirected Discord slash command '{Command}' ({Summary}) for workspace {WorkspaceId} using permission '{PermissionKey}'.")]
    private static partial void LogApiRedirectSucceeded(ILogger logger, Guid workspaceId, string command, string summary, string permissionKey);

    /// <summary>
    /// Logs a warning when redirecting a slash command to Discord REST APIs fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed redirecting Discord slash command '{Command}' for workspace {WorkspaceId}.")]
    private static partial void LogApiRedirectFailed(ILogger logger, Guid workspaceId, string command, Exception exception);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Enumerates the privileged Discord slash command kinds handled by <see cref="DiscordOutboundChatInterceptor"/>.
    /// </summary>
    private enum PrivilegedCommandKind
    {
        Timeout = 0,
        Ban = 1,
        Unban = 2,
        Kick = 3,
        Purge = 4,
        Slowmode = 5,
        Role = 6,
    }

    /// <summary>
    /// Metadata descriptor for a privileged Discord slash command.
    /// </summary>
    private sealed record PrivilegedCommandSpec(PrivilegedCommandKind Kind, string RequiredPermissionKey);

    /// <summary>
    /// Validated arguments extracted from a privileged Discord slash command.
    /// </summary>
    private sealed record ParsedCommandArgs(
        string TargetId,
        string? SecondaryId,
        int? IntValue,
        string? Reason,
        IReadOnlyList<string> MessageIds,
        bool IsRoleAdd,
        string? EffectivePermissionKey,
        string Summary);

    /// <summary>
    /// Holds an acquired <see cref="DiscordWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, DiscordWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="IDiscordWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="DiscordWorkspaceSessionLease"/>, if available.
        /// </summary>
        public DiscordWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (this._scope.HasValue)
            {
                await this._scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Nested Types
}
