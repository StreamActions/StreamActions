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
using StreamActions.Common.Net;
using StreamActions.YouTube.Api.LiveChatBans;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Actions;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.YouTube.UI.Platforms;

/// <summary>
/// Intercepts YouTube-targeted outbound chat messages to convert safe <c>/me</c> commands into <c>* text</c>
/// and redirect authorized Action Block moderation slash commands to YouTube Live Chat APIs.
/// </summary>
public sealed partial class YouTubeOutboundChatInterceptor : IOutboundChatInterceptor
{
    #region Public Constants

    /// <summary>
    /// Stable identifier reported on <see cref="OutboundChatInterceptionResult.InterceptorId"/>.
    /// </summary>
    public const string InterceptorIdentifier = "youtube.outbound_chat_interceptor";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for YouTube.
    /// </summary>
    private const string _youtubePlatformId = "youtube";

    /// <summary>
    /// Default timeout duration in seconds when omitted from <c>/timeout</c>.
    /// </summary>
    private const ulong _defaultTimeoutSeconds = 300UL;

    /// <summary>
    /// Maximum YouTube temporary ban duration in seconds (24 hours).
    /// </summary>
    private const ulong _maxTimeoutSeconds = 86_400UL;

    /// <summary>
    /// Metadata table mapping privileged YouTube slash commands to their required permission and execution behavior.
    /// </summary>
    private static readonly FrozenDictionary<string, PrivilegedCommandSpec> _privilegedCommands =
        new Dictionary<string, PrivilegedCommandSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["/timeout"] = new(PrivilegedCommandKind.Timeout, YouTubeActionPermissions.ModerationTimeout),
            ["/ban"] = new(PrivilegedCommandKind.Ban, YouTubeActionPermissions.ModerationBan),
            ["/unban"] = new(PrivilegedCommandKind.Unban, YouTubeActionPermissions.ModerationUnban),
            ["/delete"] = new(PrivilegedCommandKind.Delete, YouTubeActionPermissions.ChatDelete),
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
    private readonly IYouTubeWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Optional direct permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Logger for slash-command interception and YouTube API redirection diagnostics.
    /// </summary>
    private readonly ILogger<YouTubeOutboundChatInterceptor> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeOutboundChatInterceptor"/> class using <see cref="IServiceScopeFactory"/>.
    /// </summary>
    /// <param name="scopeFactory">The DI scope factory used to resolve scoped YouTube session and permission services.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeOutboundChatInterceptor(
        IServiceScopeFactory scopeFactory,
        ILogger<YouTubeOutboundChatInterceptor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._logger = logger ?? NullLogger<YouTubeOutboundChatInterceptor>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeOutboundChatInterceptor"/> class with explicit test doubles.
    /// </summary>
    /// <param name="sessionProvider">The workspace YouTube session provider.</param>
    /// <param name="permissionService">Optional permission evaluation service.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal YouTubeOutboundChatInterceptor(
        IYouTubeWorkspaceSessionProvider sessionProvider,
        IPermissionService? permissionService = null,
        ILogger<YouTubeOutboundChatInterceptor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._permissionService = permissionService;
        this._logger = logger ?? NullLogger<YouTubeOutboundChatInterceptor>.Instance;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _youtubePlatformId;

    /// <inheritdoc/>
    public int Order => 0;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "YouTube API redirect failures must be converted into structured Reject results rather than crashing the outbound dispatcher.")]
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

            string converted = string.Concat("* ", argsText.Trim());
            return OutboundChatInterceptionResult.Modify(
                converted,
                summary: "Converted '/me' to YouTube action text '* <text>'.",
                interceptorId: InterceptorIdentifier);
        }

        if (!_privilegedCommands.TryGetValue(command, out PrivilegedCommandSpec? spec))
        {
            return OutboundChatInterceptionResult.Allow();
        }

        // Gate 1: Simulcast protection — refuse privileged YouTube commands when simulcasting unless explicitly targeted.
        if (context.IsSimulcasting && !context.IsSinglePlatformTarget)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged YouTube command '{command}' during simulcast; target scope must be SpecificPlatform for YouTube.",
                InterceptorIdentifier);
        }

        // Gate 2: Source gate — only Action Block flows may trigger privileged YouTube API slash-command redirects.
        if (context.OriginalMessage.Source != OutboundChatMessageSource.ActionBlock)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged YouTube command '{command}' from non-ActionBlock source '{context.OriginalMessage.Source}'.",
                InterceptorIdentifier);
        }

        // Gate 3: Privilege gate — require triggering actor and evaluate permission.
        if (context.OriginalMessage.TriggeringActor is not { } actor)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged YouTube command '{command}' because no triggering actor identity was provided.",
                InterceptorIdentifier);
        }

        (bool isAuthorized, string? denyReason) = await this.EvaluatePrivilegeAsync(
            context,
            actor,
            spec,
            command,
            cancellationToken).ConfigureAwait(false);

        if (!isAuthorized)
        {
            return OutboundChatInterceptionResult.Reject(
                denyReason ?? $"Actor '{actor.Username}' is not authorized to execute '{command}' ({spec.RequiredPermissionKey}).",
                InterceptorIdentifier);
        }

        // Gate 4: Argument validation.
        if (!TryParseCommandArguments(spec.Kind, command, argsText, out ParsedCommandArgs? parsedArgs, out string? validationError))
        {
            return OutboundChatInterceptionResult.Reject(validationError, InterceptorIdentifier);
        }

        // Gate 5: DryRun gate — preview without acquiring a session or issuing any HTTP calls.
        if (context.IsDryRun)
        {
            return OutboundChatInterceptionResult.Cancel(
                $"[DryRun] Would redirect '{command}' to YouTube Live API ({parsedArgs.Summary}) [permission: {spec.RequiredPermissionKey}]",
                InterceptorIdentifier);
        }

        // Gate 6: Live execution via YouTube Live APIs.
        AcquiredSession acquired = await this.AcquireSessionAsync(context.WorkspaceId, context.Services, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, context.WorkspaceId, command);
                return OutboundChatInterceptionResult.Reject(
                    $"YouTube session lease is unavailable for workspace {context.WorkspaceId} to execute '{command}'.",
                    InterceptorIdentifier);
            }

            string liveChatId = await this.ResolveLiveChatIdAsync(context, lease, cancellationToken).ConfigureAwait(false);
            if (spec.Kind is PrivilegedCommandKind.Timeout or PrivilegedCommandKind.Ban && string.IsNullOrWhiteSpace(liveChatId))
            {
                return OutboundChatInterceptionResult.Reject(
                    $"Active YouTube liveChatId is unavailable for workspace {context.WorkspaceId} to execute '{command}'.",
                    InterceptorIdentifier);
            }

            try
            {
                await ExecuteYouTubeCommandAsync(lease, liveChatId, spec, parsedArgs).ConfigureAwait(false);
                LogApiRedirectSucceeded(this._logger, context.WorkspaceId, command, parsedArgs.Summary, spec.RequiredPermissionKey);
                return OutboundChatInterceptionResult.Cancel(
                    $"Redirected '{command}' to YouTube Live API ({parsedArgs.Summary}).",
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
                    $"YouTube Live API redirect for '{command}' failed: {ex.Message}",
                    InterceptorIdentifier);
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Evaluates whether <paramref name="actor"/> holds <see cref="PrivilegedCommandSpec.RequiredPermissionKey"/>.
    /// </summary>
    private async ValueTask<(bool IsAuthorized, string? DenyReason)> EvaluatePrivilegeAsync(
        OutboundChatInterceptionContext context,
        PlatformUserIdentity actor,
        PrivilegedCommandSpec spec,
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
                    .EvaluateAsync(context.WorkspaceId, actor, spec.RequiredPermissionKey, cancellationToken)
                    .ConfigureAwait(false);

                return evaluation.IsAllowed
                    ? (true, null)
                    : (false, $"Actor '{actor.Username}' lacks permission '{spec.RequiredPermissionKey}' for '{command}': {(string.IsNullOrWhiteSpace(evaluation.Reason) ? "Denied" : evaluation.Reason)}.");
            }

            bool hasDesignation = (actor.Designations & (PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator)) != 0;
            return hasDesignation
                ? (true, null)
                : (false, $"Actor '{actor.Username}' lacks required role designation for '{command}' (permission: {spec.RequiredPermissionKey}).");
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
    /// Resolves the target <c>liveChatId</c> from context, active broadcast state, or channel fallback.
    /// </summary>
    private async ValueTask<string> ResolveLiveChatIdAsync(
        OutboundChatInterceptionContext context,
        YouTubeWorkspaceSessionLease lease,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(context.TargetChannelId)
            && !string.Equals(context.TargetChannelId.Trim(), lease.ChannelId, StringComparison.OrdinalIgnoreCase))
        {
            return context.TargetChannelId.Trim();
        }

        IYouTubeBroadcastResolver? resolver = context.Services?.GetService<IYouTubeBroadcastResolver>();
        if (resolver is null && this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                resolver = scope.ServiceProvider.GetService<IYouTubeBroadcastResolver>();
                if (resolver is not null)
                {
                    YouTubeBroadcastState? state = await resolver.GetStateAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(state?.LiveChatId))
                    {
                        return state.LiveChatId;
                    }
                }
            }
        }
        else if (resolver is not null)
        {
            YouTubeBroadcastState? state = await resolver.GetStateAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(state?.LiveChatId))
            {
                return state.LiveChatId;
            }
        }

        return context.TargetChannelId?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Executes the validated YouTube Live API request for <paramref name="spec"/>.
    /// </summary>
    private static async ValueTask ExecuteYouTubeCommandAsync(
        YouTubeWorkspaceSessionLease lease,
        string liveChatId,
        PrivilegedCommandSpec spec,
        ParsedCommandArgs args)
    {
        switch (spec.Kind)
        {
            case PrivilegedCommandKind.Timeout:
                {
                    LiveChatBan? response = await LiveChatBan.InsertAsync(
                        lease.YouTubeSession,
                        liveChatId,
                        args.TargetId,
                        LiveChatBanTypes.Temporary,
                        args.DurationSeconds ?? _defaultTimeoutSeconds).ConfigureAwait(false);
                    EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Ban:
                {
                    LiveChatBan? response = await LiveChatBan.InsertAsync(
                        lease.YouTubeSession,
                        liveChatId,
                        args.TargetId,
                        LiveChatBanTypes.Permanent).ConfigureAwait(false);
                    EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Unban:
                {
                    JsonApiResponse? response = await LiveChatBan
                        .DeleteAsync(lease.YouTubeSession, args.TargetId)
                        .ConfigureAwait(false);
                    EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Delete:
                {
                    JsonApiResponse? response = await LiveChatMessage
                        .DeleteAsync(lease.YouTubeSession, args.TargetId)
                        .ConfigureAwait(false);
                    EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, "Unsupported YouTube slash command.");
        }
    }

    /// <summary>
    /// Validates that <paramref name="response"/> succeeded and throws an <see cref="InvalidOperationException"/> otherwise.
    /// </summary>
    private static void EnsureSuccess(JsonApiResponse? response, string operationName)
    {
        if (response is null)
        {
            throw new InvalidOperationException($"YouTube API request '{operationName}' returned an empty response.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"YouTube API request '{operationName}' failed with status {(int)response.Status} ({response.Status}).");
        }
    }

    /// <summary>
    /// Acquires a <see cref="YouTubeWorkspaceSessionLease"/> from the explicit provider, request scope, or singleton scope factory.
    /// </summary>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        IServiceProvider? services,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            YouTubeWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        IYouTubeWorkspaceSessionProvider? scopedProvider = services?.GetService<IYouTubeWorkspaceSessionProvider>();
        if (scopedProvider is not null)
        {
            YouTubeWorkspaceSessionLease? lease = await scopedProvider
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
            IYouTubeWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            YouTubeWorkspaceSessionLease? lease = await provider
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
    /// Parses and validates arguments for a privileged YouTube slash command.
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
                    if (tokens.Length == 0 || string.IsNullOrWhiteSpace(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a target channelId.";
                        return false;
                    }

                    ulong durationSeconds = _defaultTimeoutSeconds;
                    if (tokens.Length >= 2)
                    {
                        if (!ulong.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedDuration)
                            || parsedDuration == 0)
                        {
                            parsed = null;
                            error = $"Command '{command}' requires a positive integer duration in seconds.";
                            return false;
                        }

                        durationSeconds = Math.Min(parsedDuration, _maxTimeoutSeconds);
                    }

                    string targetChannelId = tokens[0].Trim();
                    parsed = new ParsedCommandArgs(targetChannelId, durationSeconds, $"timeout channelId='{targetChannelId}' duration={durationSeconds}s");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Ban:
                {
                    if (tokens.Length == 0 || string.IsNullOrWhiteSpace(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a target channelId.";
                        return false;
                    }

                    string targetChannelId = tokens[0].Trim();
                    parsed = new ParsedCommandArgs(targetChannelId, DurationSeconds: null, $"ban channelId='{targetChannelId}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Unban:
                {
                    if (tokens.Length == 0 || string.IsNullOrWhiteSpace(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a banId.";
                        return false;
                    }

                    string banId = tokens[0].Trim();
                    parsed = new ParsedCommandArgs(banId, DurationSeconds: null, $"unban banId='{banId}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Delete:
                {
                    if (tokens.Length == 0 || string.IsNullOrWhiteSpace(tokens[0]))
                    {
                        parsed = null;
                        error = $"Command '{command}' requires a messageId.";
                        return false;
                    }

                    string messageId = tokens[0].Trim();
                    parsed = new ParsedCommandArgs(messageId, DurationSeconds: null, $"delete messageId='{messageId}'");
                    error = null;
                    return true;
                }

            default:
                parsed = null;
                error = $"Unsupported YouTube command '{command}'.";
                return false;
        }
    }

    /// <summary>
    /// Logs a warning when no YouTube session lease is available to execute a slash command.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube session lease is unavailable for workspace {WorkspaceId} while executing '{Command}'.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId, string command);

    /// <summary>
    /// Logs when a privileged Action Block slash command is redirected to YouTube Live APIs.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "Redirected YouTube slash command '{Command}' ({Summary}) for workspace {WorkspaceId} using permission '{PermissionKey}'.")]
    private static partial void LogApiRedirectSucceeded(ILogger logger, Guid workspaceId, string command, string summary, string permissionKey);

    /// <summary>
    /// Logs a warning when redirecting a slash command to YouTube Live APIs fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed redirecting YouTube slash command '{Command}' for workspace {WorkspaceId}.")]
    private static partial void LogApiRedirectFailed(ILogger logger, Guid workspaceId, string command, Exception exception);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Enumerates the privileged YouTube slash command kinds handled by <see cref="YouTubeOutboundChatInterceptor"/>.
    /// </summary>
    private enum PrivilegedCommandKind
    {
        Timeout = 0,
        Ban = 1,
        Unban = 2,
        Delete = 3,
    }

    /// <summary>
    /// Metadata descriptor for a privileged YouTube slash command.
    /// </summary>
    private sealed record PrivilegedCommandSpec(PrivilegedCommandKind Kind, string RequiredPermissionKey);

    /// <summary>
    /// Validated arguments extracted from a privileged YouTube slash command.
    /// </summary>
    private sealed record ParsedCommandArgs(string TargetId, ulong? DurationSeconds, string Summary);

    /// <summary>
    /// Holds an acquired <see cref="YouTubeWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, YouTubeWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="IYouTubeWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="YouTubeWorkspaceSessionLease"/>, if available.
        /// </summary>
        public YouTubeWorkspaceSessionLease? Lease { get; } = lease;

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
