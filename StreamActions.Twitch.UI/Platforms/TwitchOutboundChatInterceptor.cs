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
using StreamActions.Twitch.Api.Ads;
using StreamActions.Twitch.Api.Chat;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Moderation;
using StreamActions.Twitch.Api.Moderation.Objects;
using StreamActions.Twitch.Api.Raids.Objects;
using StreamActions.Twitch.Api.Streams;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Actions;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using TwitchChatMessage = StreamActions.Twitch.Api.Moderation.Objects.ChatMessage;

namespace StreamActions.Twitch.UI.Platforms;

/// <summary>
/// Intercepts Twitch-targeted outbound chat messages to convert safe <c>/me</c> commands into IRC ACTION envelopes
/// and redirect authorized Action Block slash commands to their corresponding Twitch Helix APIs.
/// </summary>
public sealed partial class TwitchOutboundChatInterceptor : IOutboundChatInterceptor
{
    #region Public Constants

    /// <summary>
    /// Stable identifier reported on <see cref="OutboundChatInterceptionResult.InterceptorId"/>.
    /// </summary>
    public const string InterceptorIdentifier = "twitch.outbound_chat_interceptor";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    /// <summary>
    /// Default timeout duration in seconds when omitted from <c>/timeout</c>.
    /// </summary>
    private const int _defaultTimeoutSeconds = 600;

    /// <summary>
    /// Maximum Twitch Helix timeout duration in seconds (14 days).
    /// </summary>
    private const int _maxTimeoutSeconds = 1_209_600;

    /// <summary>
    /// Default commercial length in seconds when omitted from <c>/commercial</c>.
    /// </summary>
    private const int _defaultCommercialLengthSeconds = 30;

    /// <summary>
    /// Maximum Twitch Helix commercial length in seconds.
    /// </summary>
    private const int _maxCommercialLengthSeconds = 180;

    /// <summary>
    /// Maximum character length for Twitch Helix moderation reasons and chat announcements.
    /// </summary>
    private const int _maxModerationReasonLength = 500;

    /// <summary>
    /// Maximum character length for Twitch stream marker descriptions.
    /// </summary>
    private const int _maxMarkerDescriptionLength = 140;

    /// <summary>
    /// Maximum Twitch Helix follower-only duration in minutes (90 days).
    /// </summary>
    private const int _maxFollowersDurationMinutes = 129_600;

    /// <summary>
    /// Minimum Twitch Helix slow-mode wait duration in seconds.
    /// </summary>
    private const int _minSlowModeSeconds = 3;

    /// <summary>
    /// Maximum Twitch Helix slow-mode wait duration in seconds.
    /// </summary>
    private const int _maxSlowModeSeconds = 120;

    /// <summary>
    /// Metadata table mapping normalized Twitch slash commands to their required permission and execution behavior.
    /// </summary>
    private static readonly FrozenDictionary<string, PrivilegedCommandSpec> _privilegedCommands =
        new Dictionary<string, PrivilegedCommandSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["/ban"] = new(PrivilegedCommandKind.Ban, TwitchActionPermissions.ModerationBanUser, BroadcasterOnly: false),
            ["/timeout"] = new(PrivilegedCommandKind.Timeout, TwitchActionPermissions.ModerationBanUser, BroadcasterOnly: false),
            ["/unban"] = new(PrivilegedCommandKind.Unban, TwitchActionPermissions.ModerationUnbanUser, BroadcasterOnly: false),
            ["/untimeout"] = new(PrivilegedCommandKind.Unban, TwitchActionPermissions.ModerationUnbanUser, BroadcasterOnly: false),
            ["/warn"] = new(PrivilegedCommandKind.Warn, TwitchActionPermissions.ModerationWarnUser, BroadcasterOnly: false),
            ["/clear"] = new(PrivilegedCommandKind.Clear, TwitchActionPermissions.ModerationDeleteMessages, BroadcasterOnly: false),
            ["/delete"] = new(PrivilegedCommandKind.Delete, TwitchActionPermissions.ModerationDeleteMessages, BroadcasterOnly: false),
            ["/announce"] = new(PrivilegedCommandKind.AnnouncePrimary, TwitchActionPermissions.ChatAnnounce, BroadcasterOnly: false),
            ["/announceblue"] = new(PrivilegedCommandKind.AnnounceBlue, TwitchActionPermissions.ChatAnnounce, BroadcasterOnly: false),
            ["/announcegreen"] = new(PrivilegedCommandKind.AnnounceGreen, TwitchActionPermissions.ChatAnnounce, BroadcasterOnly: false),
            ["/announceorange"] = new(PrivilegedCommandKind.AnnounceOrange, TwitchActionPermissions.ChatAnnounce, BroadcasterOnly: false),
            ["/announcepurple"] = new(PrivilegedCommandKind.AnnouncePurple, TwitchActionPermissions.ChatAnnounce, BroadcasterOnly: false),
            ["/shoutout"] = new(PrivilegedCommandKind.Shoutout, TwitchActionPermissions.ChatSendShoutout, BroadcasterOnly: false),
            ["/slow"] = new(PrivilegedCommandKind.SlowOn, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/slowoff"] = new(PrivilegedCommandKind.SlowOff, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/followers"] = new(PrivilegedCommandKind.FollowersOn, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/followersoff"] = new(PrivilegedCommandKind.FollowersOff, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/subscribers"] = new(PrivilegedCommandKind.SubscribersOn, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/subscribersoff"] = new(PrivilegedCommandKind.SubscribersOff, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/emoteonly"] = new(PrivilegedCommandKind.EmoteOnlyOn, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/emoteonlyoff"] = new(PrivilegedCommandKind.EmoteOnlyOff, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/uniquechat"] = new(PrivilegedCommandKind.UniqueChatOn, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/uniquechatoff"] = new(PrivilegedCommandKind.UniqueChatOff, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/r9kbeta"] = new(PrivilegedCommandKind.UniqueChatOn, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/r9kbetaoff"] = new(PrivilegedCommandKind.UniqueChatOff, TwitchActionPermissions.ChatUpdateSettings, BroadcasterOnly: false),
            ["/shield"] = new(PrivilegedCommandKind.ShieldOn, TwitchActionPermissions.ModerationUpdateShieldMode, BroadcasterOnly: false),
            ["/shieldoff"] = new(PrivilegedCommandKind.ShieldOff, TwitchActionPermissions.ModerationUpdateShieldMode, BroadcasterOnly: false),
            ["/raid"] = new(PrivilegedCommandKind.Raid, TwitchActionPermissions.RaidsStart, BroadcasterOnly: true),
            ["/unraid"] = new(PrivilegedCommandKind.Unraid, TwitchActionPermissions.RaidsCancel, BroadcasterOnly: true),
            ["/commercial"] = new(PrivilegedCommandKind.Commercial, TwitchActionPermissions.AdsStartCommercial, BroadcasterOnly: true),
            ["/marker"] = new(PrivilegedCommandKind.Marker, TwitchActionPermissions.StreamsCreateMarker, BroadcasterOnly: false),
            ["/vip"] = new(PrivilegedCommandKind.AddVip, TwitchActionPermissions.ChannelsAddVip, BroadcasterOnly: true),
            ["/unvip"] = new(PrivilegedCommandKind.RemoveVip, TwitchActionPermissions.ChannelsRemoveVip, BroadcasterOnly: true),
            ["/mod"] = new(PrivilegedCommandKind.AddModerator, TwitchActionPermissions.ModerationAddModerator, BroadcasterOnly: true),
            ["/unmod"] = new(PrivilegedCommandKind.RemoveModerator, TwitchActionPermissions.ModerationRemoveModerator, BroadcasterOnly: true),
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
    private readonly ITwitchWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Optional direct permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Logger for slash-command interception and Helix redirection diagnostics.
    /// </summary>
    private readonly ILogger<TwitchOutboundChatInterceptor> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchOutboundChatInterceptor"/> class using <see cref="IServiceScopeFactory"/>.
    /// </summary>
    /// <param name="scopeFactory">The DI scope factory used to resolve scoped Twitch session and permission services.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchOutboundChatInterceptor(
        IServiceScopeFactory scopeFactory,
        ILogger<TwitchOutboundChatInterceptor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._logger = logger ?? NullLogger<TwitchOutboundChatInterceptor>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchOutboundChatInterceptor"/> class with explicit test doubles.
    /// </summary>
    /// <param name="sessionProvider">The workspace Twitch session provider.</param>
    /// <param name="permissionService">Optional permission evaluation service.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchOutboundChatInterceptor(
        ITwitchWorkspaceSessionProvider sessionProvider,
        IPermissionService? permissionService = null,
        ILogger<TwitchOutboundChatInterceptor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._permissionService = permissionService;
        this._logger = logger ?? NullLogger<TwitchOutboundChatInterceptor>.Instance;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _twitchPlatformId;

    /// <inheritdoc/>
    public int Order => 0;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Helix redirect failures must be converted into structured Reject results rather than crashing the outbound dispatcher.")]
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

            string converted = SendChatParameters.ConvertMessageToSlashMe(string.Concat("/me ", argsText));
            return OutboundChatInterceptionResult.Modify(
                converted,
                summary: "Converted '/me' to Twitch IRC ACTION envelope.",
                interceptorId: InterceptorIdentifier);
        }

        if (!_privilegedCommands.TryGetValue(command, out PrivilegedCommandSpec? spec))
        {
            return OutboundChatInterceptionResult.Allow();
        }

        // Gate 1: Simulcast protection — refuse privileged Twitch commands when broadcasting to multiple platforms unless explicitly targeted.
        if (context.IsSimulcasting && !context.IsSinglePlatformTarget)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged Twitch command '{command}' during simulcast; target scope must be SpecificPlatform for Twitch.",
                InterceptorIdentifier);
        }

        // Gate 2: Source gate — only Action Block flows may trigger privileged Twitch Helix slash-command redirects.
        if (context.OriginalMessage.Source != OutboundChatMessageSource.ActionBlock)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged Twitch command '{command}' from non-ActionBlock source '{context.OriginalMessage.Source}'.",
                InterceptorIdentifier);
        }

        // Gate 3: Privilege gate — require triggering actor and evaluate workspace permission (or fallback role designations).
        if (context.OriginalMessage.TriggeringActor is not { } actor)
        {
            return OutboundChatInterceptionResult.Reject(
                $"Rejected privileged Twitch command '{command}' because no triggering actor identity was provided.",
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
                $"[DryRun] Would redirect '{command}' to Twitch Helix ({parsedArgs.Summary}) [permission: {spec.RequiredPermissionKey}]",
                InterceptorIdentifier);
        }

        // Gate 6: Live execution via Twitch Helix APIs.
        AcquiredSession acquired = await this.AcquireSessionAsync(context.WorkspaceId, context.Services, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease || string.IsNullOrWhiteSpace(lease.BroadcasterId))
            {
                LogMissingSession(this._logger, context.WorkspaceId, command);
                return OutboundChatInterceptionResult.Reject(
                    $"Twitch session lease is unavailable for workspace {context.WorkspaceId} to execute '{command}'.",
                    InterceptorIdentifier);
            }

            string broadcasterId = string.IsNullOrWhiteSpace(context.TargetChannelId)
                ? lease.BroadcasterId
                : context.TargetChannelId.Trim();
            string moderatorId = lease.BroadcasterId;

            try
            {
                await ExecuteHelixCommandAsync(
                    lease,
                    broadcasterId,
                    moderatorId,
                    spec,
                    parsedArgs,
                    cancellationToken).ConfigureAwait(false);

                LogHelixRedirectSucceeded(this._logger, context.WorkspaceId, command, parsedArgs.Summary, spec.RequiredPermissionKey);
                return OutboundChatInterceptionResult.Cancel(
                    $"Redirected '{command}' to Twitch Helix ({parsedArgs.Summary}).",
                    InterceptorIdentifier);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogHelixRedirectFailed(this._logger, context.WorkspaceId, command, ex);
                return OutboundChatInterceptionResult.Reject(
                    $"Twitch Helix redirect for '{command}' failed: {ex.Message}",
                    InterceptorIdentifier);
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Evaluates whether <paramref name="actor"/> holds <see cref="PrivilegedCommandSpec.RequiredPermissionKey"/>.
    /// </summary>
    /// <param name="context">The interception context.</param>
    /// <param name="actor">The triggering actor identity.</param>
    /// <param name="spec">The privileged command specification.</param>
    /// <param name="command">The slash command token.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Authorization status and optional denial reason.</returns>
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

                if (evaluation.IsAllowed)
                {
                    return (true, null);
                }

                return (false, $"Actor '{actor.Username}' lacks permission '{spec.RequiredPermissionKey}' for '{command}': {(string.IsNullOrWhiteSpace(evaluation.Reason) ? "Denied" : evaluation.Reason)}.");
            }

            bool hasDesignation = spec.BroadcasterOnly
                ? (actor.Designations & PlatformUserDesignations.Broadcaster) != 0
                : (actor.Designations & (PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator)) != 0;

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
    /// Acquires a <see cref="TwitchWorkspaceSessionLease"/> from the explicit provider, request scope, or singleton scope factory.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="services">Optional scoped service provider from the interception context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AcquiredSession"/> wrapping the lease and optional DI scope.</returns>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        IServiceProvider? services,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            TwitchWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        ITwitchWorkspaceSessionProvider? scopedProvider = services?.GetService<ITwitchWorkspaceSessionProvider>();
        if (scopedProvider is not null)
        {
            TwitchWorkspaceSessionLease? lease = await scopedProvider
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
            ITwitchWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<ITwitchWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            TwitchWorkspaceSessionLease? lease = await provider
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
    /// Executes the validated Twitch Helix API call corresponding to <paramref name="spec"/> and <paramref name="args"/>.
    /// </summary>
    /// <param name="lease">The active workspace Twitch session lease.</param>
    /// <param name="broadcasterId">The target broadcaster ID.</param>
    /// <param name="moderatorId">The moderator/sender ID matching the token identity.</param>
    /// <param name="spec">The privileged command specification.</param>
    /// <param name="args">The validated parsed command arguments.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous Helix operation.</returns>
    private static async ValueTask ExecuteHelixCommandAsync(
        TwitchWorkspaceSessionLease lease,
        string broadcasterId,
        string moderatorId,
        PrivilegedCommandSpec spec,
        ParsedCommandArgs args,
        CancellationToken cancellationToken)
    {
        switch (spec.Kind)
        {
            case PrivilegedCommandKind.Ban:
                {
                    string userId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "user", cancellationToken)
                        .ConfigureAwait(false);

                    ResponseData<Ban>? response = await Ban.BanUser(
                        lease.TwitchSession,
                        broadcasterId,
                        moderatorId,
                        new BanUserParameters
                        {
                            Data = new BanUserData
                            {
                                UserId = userId,
                                DurationSeconds = null,
                                Reason = args.Text,
                            },
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Timeout:
                {
                    string userId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "user", cancellationToken)
                        .ConfigureAwait(false);

                    ResponseData<Ban>? response = await Ban.BanUser(
                        lease.TwitchSession,
                        broadcasterId,
                        moderatorId,
                        new BanUserParameters
                        {
                            Data = new BanUserData
                            {
                                UserId = userId,
                                DurationSeconds = args.NumericValue ?? _defaultTimeoutSeconds,
                                Reason = args.Text,
                            },
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Unban:
                {
                    string userId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "user", cancellationToken)
                        .ConfigureAwait(false);

                    JsonApiResponse? response = await Ban
                        .UnbanUser(lease.TwitchSession, broadcasterId, moderatorId, userId)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Warn:
                {
                    string userId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "user", cancellationToken)
                        .ConfigureAwait(false);

                    ResponseData<Warning>? response = await Warning.WarnChatUser(
                        lease.TwitchSession,
                        broadcasterId,
                        moderatorId,
                        new WarnChatUserParameters
                        {
                            Data = new WarnChatUserData
                            {
                                UserId = userId,
                                Reason = args.Text,
                            },
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Clear:
                {
                    JsonApiResponse? response = await TwitchChatMessage
                        .DeleteChatMessages(lease.TwitchSession, broadcasterId, moderatorId, messageId: null)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Delete:
                {
                    JsonApiResponse? response = await TwitchChatMessage
                        .DeleteChatMessages(lease.TwitchSession, broadcasterId, moderatorId, args.TargetUser)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.AnnouncePrimary:
            case PrivilegedCommandKind.AnnounceBlue:
            case PrivilegedCommandKind.AnnounceGreen:
            case PrivilegedCommandKind.AnnounceOrange:
            case PrivilegedCommandKind.AnnouncePurple:
                {
                    Announcement.AnnouncementColor color = GetAnnouncementColor(spec.Kind);

                    JsonApiResponse? response = await Announcement.SendChatAnnouncement(
                        lease.TwitchSession,
                        broadcasterId,
                        moderatorId,
                        new Announcement
                        {
                            Message = args.Text,
                            Color = color,
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Shoutout:
                {
                    string toBroadcasterId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "toBroadcaster", cancellationToken)
                        .ConfigureAwait(false);

                    JsonApiResponse? response = await Shoutout
                        .SendShoutout(lease.TwitchSession, broadcasterId, toBroadcasterId, moderatorId)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.SlowOn:
            case PrivilegedCommandKind.SlowOff:
            case PrivilegedCommandKind.FollowersOn:
            case PrivilegedCommandKind.FollowersOff:
            case PrivilegedCommandKind.SubscribersOn:
            case PrivilegedCommandKind.SubscribersOff:
            case PrivilegedCommandKind.EmoteOnlyOn:
            case PrivilegedCommandKind.EmoteOnlyOff:
            case PrivilegedCommandKind.UniqueChatOn:
            case PrivilegedCommandKind.UniqueChatOff:
                {
                    ChatSettings settings = BuildChatSettingsUpdate(spec.Kind, args.NumericValue);

                    ResponseData<ChatSettings>? response = await ChatSettings
                        .UpdateChatSettings(lease.TwitchSession, broadcasterId, moderatorId, settings)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.ShieldOn:
            case PrivilegedCommandKind.ShieldOff:
                {
                    ResponseData<ShieldMode>? response = await ShieldMode.UpdateShieldModeStatus(
                        lease.TwitchSession,
                        broadcasterId,
                        moderatorId,
                        new ShieldModeUpdateParameters
                        {
                            IsActive = spec.Kind == PrivilegedCommandKind.ShieldOn,
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Raid:
                {
                    string toBroadcasterId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "toBroadcaster", cancellationToken)
                        .ConfigureAwait(false);

                    ResponseData<Raid>? response = await Raid
                        .StartARaid(lease.TwitchSession, broadcasterId, toBroadcasterId)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Unraid:
                {
                    JsonApiResponse? response = await Raid
                        .CancelARaid(lease.TwitchSession, broadcasterId)
                        .ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Commercial:
                {
                    ResponseData<Commercial>? response = await Commercial.StartCommercial(
                        lease.TwitchSession,
                        new StartCommercialParameters
                        {
                            BroadcasterId = broadcasterId,
                            Length = args.NumericValue ?? _defaultCommercialLengthSeconds,
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.Marker:
                {
                    ResponseData<StreamMarker>? response = await StreamMarker.CreateStreamMarker(
                        lease.TwitchSession,
                        new CreateStreamMarkerParameters
                        {
                            UserId = broadcasterId,
                            Description = args.Text,
                        }).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.AddVip:
            case PrivilegedCommandKind.RemoveVip:
                {
                    string userId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "user", cancellationToken)
                        .ConfigureAwait(false);

                    JsonApiResponse? response = spec.Kind == PrivilegedCommandKind.AddVip
                        ? await VIP.AddChannelVIP(lease.TwitchSession, broadcasterId, userId).ConfigureAwait(false)
                        : await VIP.RemoveChannelVIP(lease.TwitchSession, broadcasterId, userId).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            case PrivilegedCommandKind.AddModerator:
            case PrivilegedCommandKind.RemoveModerator:
                {
                    string userId = await TwitchActionHelpers
                        .ResolveUserIdAsync(lease, args.TargetUser, "user", cancellationToken)
                        .ConfigureAwait(false);

                    JsonApiResponse? response = spec.Kind == PrivilegedCommandKind.AddModerator
                        ? await Moderator.AddChannelModerator(lease.TwitchSession, broadcasterId, userId).ConfigureAwait(false)
                        : await Moderator.RemoveChannelModerator(lease.TwitchSession, broadcasterId, userId).ConfigureAwait(false);

                    _ = TwitchActionHelpers.EnsureSuccess(response, spec.RequiredPermissionKey);
                    break;
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, "Unsupported Twitch slash command.");
        }
    }

    /// <summary>
    /// Maps an announcement <see cref="PrivilegedCommandKind"/> to its <see cref="Announcement.AnnouncementColor"/>.
    /// </summary>
    /// <param name="kind">The announcement command kind.</param>
    /// <returns>The matching <see cref="Announcement.AnnouncementColor"/>.</returns>
    private static Announcement.AnnouncementColor GetAnnouncementColor(PrivilegedCommandKind kind)
    {
        if (kind == PrivilegedCommandKind.AnnounceBlue)
        {
            return Announcement.AnnouncementColor.Blue;
        }

        if (kind == PrivilegedCommandKind.AnnounceGreen)
        {
            return Announcement.AnnouncementColor.Green;
        }

        return kind == PrivilegedCommandKind.AnnounceOrange
            ? Announcement.AnnouncementColor.Orange
            : kind == PrivilegedCommandKind.AnnouncePurple ? Announcement.AnnouncementColor.Purple : Announcement.AnnouncementColor.Primary;
    }

    /// <summary>
    /// Builds a <see cref="ChatSettings"/> patch payload for a chat-settings slash command.
    /// </summary>
    /// <param name="kind">The chat settings command kind.</param>
    /// <param name="numericValue">Optional slow-mode or follower-duration value.</param>
    /// <returns>The populated <see cref="ChatSettings"/> instance.</returns>
    private static ChatSettings BuildChatSettingsUpdate(PrivilegedCommandKind kind, int? numericValue)
    {
        if (kind == PrivilegedCommandKind.SlowOn)
        {
            return new ChatSettings { SlowMode = true, SlowModeWaitTime = numericValue };
        }

        if (kind == PrivilegedCommandKind.SlowOff)
        {
            return new ChatSettings { SlowMode = false };
        }

        if (kind == PrivilegedCommandKind.FollowersOn)
        {
            return new ChatSettings { FollowerMode = true, FollowerModeDuration = numericValue };
        }

        if (kind == PrivilegedCommandKind.FollowersOff)
        {
            return new ChatSettings { FollowerMode = false };
        }

        if (kind == PrivilegedCommandKind.SubscribersOn)
        {
            return new ChatSettings { SubscriberMode = true };
        }

        if (kind == PrivilegedCommandKind.SubscribersOff)
        {
            return new ChatSettings { SubscriberMode = false };
        }

        if (kind == PrivilegedCommandKind.EmoteOnlyOn)
        {
            return new ChatSettings { EmoteMode = true };
        }

        if (kind == PrivilegedCommandKind.EmoteOnlyOff)
        {
            return new ChatSettings { EmoteMode = false };
        }

        return kind == PrivilegedCommandKind.UniqueChatOn
            ? new ChatSettings { UniqueChatMode = true }
            : kind == PrivilegedCommandKind.UniqueChatOff ? new ChatSettings { UniqueChatMode = false } : new ChatSettings();
    }

    /// <summary>
    /// Splits a trimmed slash message into its leading command token and remaining argument text.
    /// </summary>
    /// <param name="trimmedInput">The trimmed message starting with <c>/</c>.</param>
    /// <param name="command">Outputs the command token.</param>
    /// <param name="argsText">Outputs the remaining trimmed argument text.</param>
    private static void SplitCommand(string trimmedInput, out string command, out string argsText)
    {
        for (int i = 0; i < trimmedInput.Length; i++)
        {
            if (char.IsWhiteSpace(trimmedInput[i]))
            {
                command = trimmedInput[..i];
                argsText = trimmedInput[(i + 1)..].Trim();
                return;
            }
        }

        command = trimmedInput;
        argsText = string.Empty;
    }

    /// <summary>
    /// Extracts the first whitespace-delimited token and remaining text from <paramref name="input"/>.
    /// </summary>
    /// <param name="input">The trimmed argument string.</param>
    /// <param name="firstToken">Outputs the first token, or <see cref="string.Empty"/>.</param>
    /// <param name="remainder">Outputs the remaining trimmed text.</param>
    private static void TakeFirstToken(string input, out string firstToken, out string remainder)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            firstToken = string.Empty;
            remainder = string.Empty;
            return;
        }

        string trimmed = input.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsWhiteSpace(trimmed[i]))
            {
                firstToken = trimmed[..i];
                remainder = trimmed[(i + 1)..].Trim();
                return;
            }
        }

        firstToken = trimmed;
        remainder = string.Empty;
    }

    /// <summary>
    /// Validates and parses arguments for a privileged Twitch slash command.
    /// </summary>
    /// <param name="kind">The command kind.</param>
    /// <param name="command">The original command token.</param>
    /// <param name="argsText">The remaining argument text.</param>
    /// <param name="parsed">Outputs parsed arguments when valid.</param>
    /// <param name="error">Outputs a clear validation error when invalid.</param>
    /// <returns><see langword="true"/> if arguments are valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseCommandArguments(
        PrivilegedCommandKind kind,
        string command,
        string argsText,
        [NotNullWhen(true)] out ParsedCommandArgs? parsed,
        [NotNullWhen(false)] out string? error)
    {
        switch (kind)
        {
            case PrivilegedCommandKind.Ban:
                {
                    TakeFirstToken(argsText, out string user, out string reason);
                    if (string.IsNullOrWhiteSpace(user))
                    {
                        parsed = null;
                        error = $"Usage: {command} <user> [reason]";
                        return false;
                    }

                    if (reason.Length > _maxModerationReasonLength)
                    {
                        parsed = null;
                        error = $"Reason for '{command}' cannot exceed {_maxModerationReasonLength} characters.";
                        return false;
                    }

                    string? effectiveReason = string.IsNullOrWhiteSpace(reason) ? null : reason;
                    parsed = new ParsedCommandArgs(
                        user,
                        effectiveReason,
                        null,
                        $"ban user '{user}'{(effectiveReason is not null ? $" (reason: {effectiveReason})" : string.Empty)}");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Timeout:
                {
                    TakeFirstToken(argsText, out string user, out string afterUser);
                    if (string.IsNullOrWhiteSpace(user))
                    {
                        parsed = null;
                        error = $"Usage: {command} <user> [durationSeconds] [reason]";
                        return false;
                    }

                    int durationSeconds = _defaultTimeoutSeconds;
                    string? reason = null;

                    if (!string.IsNullOrWhiteSpace(afterUser))
                    {
                        TakeFirstToken(afterUser, out string secondToken, out string afterDuration);
                        if (int.TryParse(secondToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDuration))
                        {
                            if (parsedDuration is < 1 or > _maxTimeoutSeconds)
                            {
                                parsed = null;
                                error = $"Timeout duration for '{command}' must be between 1 and {_maxTimeoutSeconds} seconds.";
                                return false;
                            }

                            durationSeconds = parsedDuration;
                            reason = string.IsNullOrWhiteSpace(afterDuration) ? null : afterDuration;
                        }
                        else
                        {
                            reason = afterUser;
                        }
                    }

                    if (reason is not null && reason.Length > _maxModerationReasonLength)
                    {
                        parsed = null;
                        error = $"Reason for '{command}' cannot exceed {_maxModerationReasonLength} characters.";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(
                        user,
                        reason,
                        durationSeconds,
                        $"timeout user '{user}' for {durationSeconds}s");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Unban:
            case PrivilegedCommandKind.Shoutout:
            case PrivilegedCommandKind.Raid:
            case PrivilegedCommandKind.AddVip:
            case PrivilegedCommandKind.RemoveVip:
            case PrivilegedCommandKind.AddModerator:
            case PrivilegedCommandKind.RemoveModerator:
                {
                    TakeFirstToken(argsText, out string user, out _);
                    if (string.IsNullOrWhiteSpace(user))
                    {
                        parsed = null;
                        error = $"Usage: {command} <user>";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(user, null, null, $"{kind} target '{user}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Warn:
                {
                    TakeFirstToken(argsText, out string user, out string reason);
                    if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(reason))
                    {
                        parsed = null;
                        error = $"Usage: {command} <user> <reason>";
                        return false;
                    }

                    if (reason.Length > _maxModerationReasonLength)
                    {
                        parsed = null;
                        error = $"Warning reason for '{command}' cannot exceed {_maxModerationReasonLength} characters.";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(user, reason, null, $"warn user '{user}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Clear:
                {
                    parsed = new ParsedCommandArgs(null, null, null, "clear chat messages");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Delete:
                {
                    TakeFirstToken(argsText, out string messageId, out _);
                    if (string.IsNullOrWhiteSpace(messageId))
                    {
                        parsed = null;
                        error = $"Usage: {command} <messageId>";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(messageId, null, null, $"delete message '{messageId}'");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.AnnouncePrimary:
            case PrivilegedCommandKind.AnnounceBlue:
            case PrivilegedCommandKind.AnnounceGreen:
            case PrivilegedCommandKind.AnnounceOrange:
            case PrivilegedCommandKind.AnnouncePurple:
                {
                    if (string.IsNullOrWhiteSpace(argsText))
                    {
                        parsed = null;
                        error = $"Usage: {command} <message>";
                        return false;
                    }

                    if (argsText.Length > _maxModerationReasonLength)
                    {
                        parsed = null;
                        error = $"Announcement message for '{command}' cannot exceed {_maxModerationReasonLength} characters.";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(null, argsText, null, $"send chat announcement ({kind})");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.SlowOn:
                {
                    if (string.IsNullOrWhiteSpace(argsText))
                    {
                        parsed = new ParsedCommandArgs(null, null, null, "enable slow mode (default)");
                        error = null;
                        return true;
                    }

                    TakeFirstToken(argsText, out string secondsToken, out _);
                    if (!int.TryParse(secondsToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds)
                        || seconds < _minSlowModeSeconds
                        || seconds > _maxSlowModeSeconds)
                    {
                        parsed = null;
                        error = $"Slow mode wait time for '{command}' must be between {_minSlowModeSeconds} and {_maxSlowModeSeconds} seconds.";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(null, null, seconds, $"enable slow mode ({seconds}s)");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.FollowersOn:
                {
                    if (string.IsNullOrWhiteSpace(argsText))
                    {
                        parsed = new ParsedCommandArgs(null, null, null, "enable follower-only mode (0m)");
                        error = null;
                        return true;
                    }

                    TakeFirstToken(argsText, out string durationToken, out _);
                    if (!TryParseFollowersDurationMinutes(durationToken, out int minutes))
                    {
                        parsed = null;
                        error = $"Follower-only duration '{durationToken}' is invalid; specify 0-{_maxFollowersDurationMinutes} minutes (e.g. 10, 10m, 2h, 1d).";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(null, null, minutes, $"enable follower-only mode ({minutes}m)");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.SlowOff:
            case PrivilegedCommandKind.FollowersOff:
            case PrivilegedCommandKind.SubscribersOn:
            case PrivilegedCommandKind.SubscribersOff:
            case PrivilegedCommandKind.EmoteOnlyOn:
            case PrivilegedCommandKind.EmoteOnlyOff:
            case PrivilegedCommandKind.UniqueChatOn:
            case PrivilegedCommandKind.UniqueChatOff:
            case PrivilegedCommandKind.ShieldOn:
            case PrivilegedCommandKind.ShieldOff:
            case PrivilegedCommandKind.Unraid:
                {
                    parsed = new ParsedCommandArgs(null, null, null, kind.ToString());
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Commercial:
                {
                    int length = _defaultCommercialLengthSeconds;
                    if (!string.IsNullOrWhiteSpace(argsText))
                    {
                        TakeFirstToken(argsText, out string lengthToken, out _);
                        if (!int.TryParse(lengthToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out length)
                            || length < 1
                            || length > _maxCommercialLengthSeconds)
                        {
                            parsed = null;
                            error = $"Commercial length for '{command}' must be between 1 and {_maxCommercialLengthSeconds} seconds.";
                            return false;
                        }
                    }

                    parsed = new ParsedCommandArgs(null, null, length, $"start commercial ({length}s)");
                    error = null;
                    return true;
                }

            case PrivilegedCommandKind.Marker:
                {
                    string? description = string.IsNullOrWhiteSpace(argsText) ? null : argsText;
                    if (description is not null && description.Length > _maxMarkerDescriptionLength)
                    {
                        parsed = null;
                        error = $"Stream marker description for '{command}' cannot exceed {_maxMarkerDescriptionLength} characters.";
                        return false;
                    }

                    parsed = new ParsedCommandArgs(
                        null,
                        description,
                        null,
                        description is null ? "create stream marker" : $"create stream marker ('{description}')");
                    error = null;
                    return true;
                }

            default:
                parsed = null;
                error = $"Unsupported command '{command}'.";
                return false;
        }
    }

    /// <summary>
    /// Parses a Twitch follower-only duration token (such as <c>10</c>, <c>10m</c>, <c>2h</c>, <c>1d</c>, <c>1w</c>, or <c>1mo</c>) into minutes.
    /// </summary>
    /// <param name="token">The raw duration token.</param>
    /// <param name="minutes">Outputs the validated duration in minutes.</param>
    /// <returns><see langword="true"/> if valid and within Twitch bounds; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseFollowersDurationMinutes(string token, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        string trimmed = token.Trim();
        int multiplier = 1;
        string numberPart = trimmed;

        if (trimmed.EndsWith("mo", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 43_200;
            numberPart = trimmed[..^2];
        }
        else if (trimmed.EndsWith('w') || trimmed.EndsWith('W'))
        {
            multiplier = 10_080;
            numberPart = trimmed[..^1];
        }
        else if (trimmed.EndsWith('d') || trimmed.EndsWith('D'))
        {
            multiplier = 1_440;
            numberPart = trimmed[..^1];
        }
        else if (trimmed.EndsWith('h') || trimmed.EndsWith('H'))
        {
            multiplier = 60;
            numberPart = trimmed[..^1];
        }
        else if (trimmed.EndsWith('m') || trimmed.EndsWith('M'))
        {
            multiplier = 1;
            numberPart = trimmed[..^1];
        }

        if (!long.TryParse(numberPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long baseValue)
            || baseValue < 0)
        {
            return false;
        }

        long totalMinutes = baseValue * multiplier;
        if (totalMinutes is < 0 or > _maxFollowersDurationMinutes)
        {
            return false;
        }

        minutes = (int)totalMinutes;
        return true;
    }

    /// <summary>
    /// Logs a warning when no Twitch session lease or broadcaster identity is available for the workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="command">The slash command attempted.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch session lease is unavailable for workspace {WorkspaceId} while redirecting '{Command}'.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId, string command);

    /// <summary>
    /// Logs an informational message when a privileged slash command is redirected to Twitch Helix.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="command">The slash command.</param>
    /// <param name="summary">The operation summary.</param>
    /// <param name="permissionKey">The authorized permission key.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Redirected outbound Twitch command '{Command}' ({Summary}) for workspace {WorkspaceId} [permission: {PermissionKey}].")]
    private static partial void LogHelixRedirectSucceeded(ILogger logger, Guid workspaceId, string command, string summary, string permissionKey);

    /// <summary>
    /// Logs a warning when redirecting a privileged slash command to Twitch Helix fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="command">The slash command.</param>
    /// <param name="exception">The exception thrown during Helix execution.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to redirect outbound Twitch command '{Command}' for workspace {WorkspaceId} to Twitch Helix.")]
    private static partial void LogHelixRedirectFailed(ILogger logger, Guid workspaceId, string command, Exception exception);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Enumerates supported privileged Twitch slash-command behaviors.
    /// </summary>
    private enum PrivilegedCommandKind
    {
        /// <summary>Permanent user ban.</summary>
        Ban,

        /// <summary>Temporary user timeout.</summary>
        Timeout,

        /// <summary>Unban or untimeout user.</summary>
        Unban,

        /// <summary>Issue native chat warning.</summary>
        Warn,

        /// <summary>Clear all chat messages.</summary>
        Clear,

        /// <summary>Delete a specific chat message.</summary>
        Delete,

        /// <summary>Send primary announcement.</summary>
        AnnouncePrimary,

        /// <summary>Send blue announcement.</summary>
        AnnounceBlue,

        /// <summary>Send green announcement.</summary>
        AnnounceGreen,

        /// <summary>Send orange announcement.</summary>
        AnnounceOrange,

        /// <summary>Send purple announcement.</summary>
        AnnouncePurple,

        /// <summary>Send broadcaster shoutout.</summary>
        Shoutout,

        /// <summary>Enable slow mode.</summary>
        SlowOn,

        /// <summary>Disable slow mode.</summary>
        SlowOff,

        /// <summary>Enable follower-only mode.</summary>
        FollowersOn,

        /// <summary>Disable follower-only mode.</summary>
        FollowersOff,

        /// <summary>Enable subscriber-only mode.</summary>
        SubscribersOn,

        /// <summary>Disable subscriber-only mode.</summary>
        SubscribersOff,

        /// <summary>Enable emote-only mode.</summary>
        EmoteOnlyOn,

        /// <summary>Disable emote-only mode.</summary>
        EmoteOnlyOff,

        /// <summary>Enable unique-chat mode.</summary>
        UniqueChatOn,

        /// <summary>Disable unique-chat mode.</summary>
        UniqueChatOff,

        /// <summary>Activate Shield Mode.</summary>
        ShieldOn,

        /// <summary>Deactivate Shield Mode.</summary>
        ShieldOff,

        /// <summary>Start a raid.</summary>
        Raid,

        /// <summary>Cancel a raid.</summary>
        Unraid,

        /// <summary>Start a commercial.</summary>
        Commercial,

        /// <summary>Create a stream marker.</summary>
        Marker,

        /// <summary>Add channel VIP.</summary>
        AddVip,

        /// <summary>Remove channel VIP.</summary>
        RemoveVip,

        /// <summary>Add channel moderator.</summary>
        AddModerator,

        /// <summary>Remove channel moderator.</summary>
        RemoveModerator,
    }

    /// <summary>
    /// Metadata describing a privileged Twitch slash command and its permission requirement.
    /// </summary>
    /// <param name="Kind">The command behavior kind.</param>
    /// <param name="RequiredPermissionKey">The <see cref="TwitchActionPermissions"/> key required to execute the command.</param>
    /// <param name="BroadcasterOnly">Whether fallback designation checks require <see cref="PlatformUserDesignations.Broadcaster"/>.</param>
    private sealed record PrivilegedCommandSpec(
        PrivilegedCommandKind Kind,
        string RequiredPermissionKey,
        bool BroadcasterOnly);

    /// <summary>
    /// Parsed and validated arguments for a privileged Twitch slash command.
    /// </summary>
    /// <param name="TargetUser">Target user identifier or login (or message ID for <c>/delete</c>).</param>
    /// <param name="Text">Reason, announcement message, or marker description.</param>
    /// <param name="NumericValue">Timeout seconds, slow mode seconds, follower minutes, or commercial length.</param>
    /// <param name="Summary">Human-readable summary of the planned or executed Helix call.</param>
    private sealed record ParsedCommandArgs(
        string? TargetUser,
        string? Text,
        int? NumericValue,
        string Summary);

    /// <summary>
    /// Holds an acquired <see cref="TwitchWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    /// <param name="scope">The owning async service scope, if created.</param>
    /// <param name="lease">The acquired workspace session lease.</param>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, TwitchWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="ITwitchWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="TwitchWorkspaceSessionLease"/>, if available.
        /// </summary>
        public TwitchWorkspaceSessionLease? Lease { get; } = lease;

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
