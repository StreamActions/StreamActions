/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Plugins;
using StreamActions.Common;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Identifies the configured or resolved Twitch EventSub event delivery transport mode.
/// </summary>
public enum TwitchEventSubTransportMode
{
    /// <summary>
    /// Automatically selects between Direct WebSocket and Conduit modes based on topology, workspace count, and prerequisites.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Direct per-workspace or pooled EventSub WebSocket connections using user access tokens.
    /// </summary>
    WebSocket = 1,

    /// <summary>
    /// Direct per-workspace EventSub webhook delivery using an App Access Token and HTTPS callback on port 443.
    /// </summary>
    Webhook = 2,

    /// <summary>
    /// Shared Twitch EventSub Conduit backed by leased WebSocket shards using an App Access Token.
    /// </summary>
    ConduitWebSocket = 3,

    /// <summary>
    /// Shared Twitch EventSub Conduit backed by webhook shards using an App Access Token and HTTPS callback on port 443.
    /// </summary>
    ConduitWebhook = 4,
}

/// <summary>
/// Captures all topology, credential, threshold, and override inputs used by <see cref="TwitchEventSubTransportResolver"/>.
/// </summary>
/// <param name="ClientId">The Twitch application client identifier.</param>
/// <param name="WorkspaceId">The workspace identifier being evaluated (or <see cref="Guid.Empty"/> when evaluating a client-level Conduit scope).</param>
/// <param name="IsInstanceApp">Whether the scope uses the instance-wide root OAuth application.</param>
/// <param name="WorkspacesForClientId">Number of Twitch-connected workspaces sharing <paramref name="ClientId"/>.</param>
/// <param name="ActiveSourceNodes">Number of active non-draining source nodes in the cluster.</param>
/// <param name="ShardingMode">Active partition assignment mode (<see cref="ShardAssignmentMode.Static"/> or <see cref="ShardAssignmentMode.DynamicLease"/>).</param>
/// <param name="TotalShards">Configured static shard count.</param>
/// <param name="RootOverride">Optional instance-level override string from settings.</param>
/// <param name="WorkspaceOverride">Optional workspace-level override string from platform extra settings.</param>
/// <param name="HasAppAccessToken">Whether a valid App Access Token is available for <paramref name="ClientId"/>.</param>
/// <param name="PublicWebhookBaseUrl">Optional externally reachable public webhook base URL string.</param>
/// <param name="HasExistingConduit">Whether a Conduit already exists for <paramref name="ClientId"/> (providing hysteresis against thrashing).</param>
/// <param name="WorkspaceThreshold">Workspace count threshold enabling Conduit mode automatically.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw nullable webhook base URL strings are validated inside TwitchEventSubTransportResolver.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Raw nullable webhook base URL strings are validated inside TwitchEventSubTransportResolver.")]
public sealed record TwitchEventSubTransportContext(
    string ClientId,
    Guid WorkspaceId,
    bool IsInstanceApp,
    int WorkspacesForClientId,
    int ActiveSourceNodes,
    ShardAssignmentMode ShardingMode,
    int TotalShards,
    string? RootOverride,
    string? WorkspaceOverride,
    bool HasAppAccessToken,
    string? PublicWebhookBaseUrl,
    bool HasExistingConduit,
    int WorkspaceThreshold = 2);

/// <summary>
/// Describes the effective EventSub transport selected by <see cref="TwitchEventSubTransportResolver"/>.
/// </summary>
/// <param name="Mode">The resolved concrete transport mode (never <see cref="TwitchEventSubTransportMode.Auto"/>).</param>
/// <param name="UsesConduit">Whether the resolved mode delivers notifications through a Twitch EventSub Conduit.</param>
/// <param name="UsesWebhook">Whether the resolved mode delivers notifications over inbound HTTPS webhooks.</param>
/// <param name="FellBackToWebSocket">Whether an explicit override could not be satisfied and fell back to <see cref="TwitchEventSubTransportMode.WebSocket"/>.</param>
/// <param name="FallbackReason">Human-readable reason when <paramref name="FellBackToWebSocket"/> is <see langword="true"/>.</param>
public sealed record TwitchEventSubTransportResolution(
    TwitchEventSubTransportMode Mode,
    bool UsesConduit,
    bool UsesWebhook,
    bool FellBackToWebSocket,
    string? FallbackReason);

/// <summary>
/// Resolves whether Twitch EventSub subscriptions for a workspace or client scope use Direct WebSocket, Direct Webhook, Conduit WebSocket, or Conduit Webhook transport.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="TwitchEventSubTransportResolver"/> class.
/// </remarks>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class TwitchEventSubTransportResolver(ILogger<TwitchEventSubTransportResolver>? logger = null)
{
    #region Public Constants

    /// <summary>
    /// Extra-settings key storing a per-workspace EventSub transport override (<c>Auto</c>, <c>WebSocket</c>, or <c>Webhook</c>).
    /// </summary>
    public const string WorkspaceTransportModeSettingKey = "eventsub_transport_mode";

    /// <summary>
    /// Canonical public path prefix for direct per-workspace Twitch EventSub webhook endpoints.
    /// </summary>
    public const string DirectWebhookPathPrefix = "/webhooks/twitch/eventsub/";

    /// <summary>
    /// Canonical public path prefix for Twitch EventSub Conduit shard webhook endpoints.
    /// </summary>
    public const string ConduitWebhookPathPrefix = "/webhooks/twitch/conduit/";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Required HTTPS port enforced by Twitch EventSub webhook subscriptions.
    /// </summary>
    private const int _twitchRequiredWebhookPort = 443;

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Logger instance for prerequisite fallback warnings.
    /// </summary>
    private readonly ILogger<TwitchEventSubTransportResolver> _logger = logger ?? NullLogger<TwitchEventSubTransportResolver>.Instance;

    #endregion Private Fields
    #region Public Constructors

    #endregion Public Constructors

    #region Public Methods

    /// <summary>
    /// Resolves the effective concrete <see cref="TwitchEventSubTransportMode"/> for <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The transport selection context.</param>
    /// <returns>A <see cref="TwitchEventSubTransportResolution"/> describing the selected transport and any fallback.</returns>
    public TwitchEventSubTransportResolution Resolve(TwitchEventSubTransportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool hasValidHttpsWebhook = TryParsePublicHttpsWebhookBaseUri(context.PublicWebhookBaseUrl, out _);
        TwitchEventSubTransportMode rootMode = ParseRootMode(context.RootOverride);

        if (context.IsInstanceApp && rootMode != TwitchEventSubTransportMode.Auto)
        {
            return this.ResolveExplicitRootMode(context, rootMode, hasValidHttpsWebhook);
        }

        int threshold = Math.Max(1, context.WorkspaceThreshold);
        bool multiNodeOrDynamic = context.ActiveSourceNodes > 1
            || context.TotalShards > 1
            || context.ShardingMode == ShardAssignmentMode.DynamicLease;
        bool meetsWorkspaceThresholdOrHysteresis = context.WorkspacesForClientId >= threshold || context.HasExistingConduit;

        TwitchEventSubTransportMode workspaceMode = ParseWorkspaceMode(context.WorkspaceOverride);
        if (context.HasAppAccessToken
            && multiNodeOrDynamic
            && meetsWorkspaceThresholdOrHysteresis
            && (context.IsInstanceApp || workspaceMode == TwitchEventSubTransportMode.Auto))
        {
            TwitchEventSubTransportMode conduitMode = hasValidHttpsWebhook
                ? TwitchEventSubTransportMode.ConduitWebhook
                : TwitchEventSubTransportMode.ConduitWebSocket;
            return CreateResolution(conduitMode, fellBack: false, fallbackReason: null);
        }

        if (workspaceMode == TwitchEventSubTransportMode.Webhook)
        {
            if (!context.HasAppAccessToken)
            {
                const string reason = "Webhook transport requires an App Access Token.";
                LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, "Webhook", reason);
                return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
            }

            if (!hasValidHttpsWebhook)
            {
                const string reason = "Webhook transport requires a valid public HTTPS base URL on port 443.";
                LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, "Webhook", reason);
                return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
            }

            return CreateResolution(TwitchEventSubTransportMode.Webhook, fellBack: false, fallbackReason: null);
        }

        return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: false, fallbackReason: null);
    }

    /// <summary>
    /// Validates whether <paramref name="rawBaseUrl"/> is an absolute HTTPS URL using port 443 with no query string or fragment.
    /// </summary>
    /// <param name="rawBaseUrl">The raw public webhook base URL string.</param>
    /// <param name="baseUri">Receives the normalized base <see cref="Uri"/> without trailing slashes when valid.</param>
    /// <returns><see langword="true"/> if valid for Twitch EventSub webhook callbacks; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Accepts raw configuration setting strings for validation.")]
    public static bool TryParsePublicHttpsWebhookBaseUri(string? rawBaseUrl, out Uri? baseUri)
    {
        if (string.IsNullOrWhiteSpace(rawBaseUrl))
        {
            baseUri = null;
            return false;
        }

        string trimmed = rawBaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed)
            || !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || parsed.Port != _twitchRequiredWebhookPort
            || string.IsNullOrWhiteSpace(parsed.Host)
            || !string.IsNullOrEmpty(parsed.Query)
            || !string.IsNullOrEmpty(parsed.Fragment))
        {
            baseUri = null;
            return false;
        }

        baseUri = Util.BuildUri(new(trimmed, UriKind.Absolute));
        return true;
    }

    /// <summary>
    /// Builds the full HTTPS callback URL string for a direct per-workspace Twitch EventSub webhook subscription.
    /// </summary>
    /// <param name="publicWebhookBaseUrl">The validated public HTTPS base URL.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The full callback URL string, or <see langword="null"/> if <paramref name="publicWebhookBaseUrl"/> is invalid or <paramref name="workspaceId"/> is empty.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Returns and accepts raw base URL strings matching Twitch EventSub callback fields.")]
    [SuppressMessage("Design", "CA1055:URI-like return values should not be strings", Justification = "Twitch EventSubTransport.Callback is typed as string?.")]
    public static string? BuildDirectWebhookCallbackUrl(string? publicWebhookBaseUrl, Guid workspaceId)
    {
        if (workspaceId == Guid.Empty || !TryParsePublicHttpsWebhookBaseUri(publicWebhookBaseUrl, out Uri? baseUri))
        {
            return null;
        }

        string normalized = baseUri!.AbsoluteUri.TrimEnd('/');
        return Util.BuildUri(new($"{normalized}{DirectWebhookPathPrefix}{workspaceId:D}", UriKind.Absolute)).AbsoluteUri;
    }

    /// <summary>
    /// Builds the full HTTPS callback URL string for a Twitch EventSub Conduit shard webhook assignment.
    /// </summary>
    /// <param name="publicWebhookBaseUrl">The validated public HTTPS base URL.</param>
    /// <param name="conduitId">The Twitch Conduit identifier.</param>
    /// <param name="shardId">The shard identifier segment (for example, <c>0</c> or <c>control</c>).</param>
    /// <returns>The full callback URL string, or <see langword="null"/> if any argument is invalid.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Returns and accepts raw base URL strings matching Twitch EventSub callback fields.")]
    [SuppressMessage("Design", "CA1055:URI-like return values should not be strings", Justification = "Twitch ConduitShardTransport.Callback is typed as string?.")]
    public static string? BuildConduitWebhookCallbackUrl(string? publicWebhookBaseUrl, string? conduitId, string? shardId)
    {
        if (string.IsNullOrWhiteSpace(conduitId)
            || string.IsNullOrWhiteSpace(shardId)
            || !TryParsePublicHttpsWebhookBaseUri(publicWebhookBaseUrl, out Uri? baseUri))
        {
            return null;
        }

        string normalized = baseUri!.AbsoluteUri.TrimEnd('/');
        string escapedConduit = Uri.EscapeDataString(conduitId.Trim());
        string escapedShard = Uri.EscapeDataString(shardId.Trim());
        return Util.BuildUri(new($"{normalized}{ConduitWebhookPathPrefix}{escapedConduit}/{escapedShard}", UriKind.Absolute)).AbsoluteUri;
    }

    /// <summary>
    /// Parses a workspace transport override string into <c>Auto</c>, <c>WebSocket</c>, or <c>Webhook</c>.
    /// </summary>
    /// <param name="rawOverride">The raw override string from workspace extra settings.</param>
    /// <returns>The normalized <see cref="TwitchEventSubTransportMode"/>.</returns>
    public static TwitchEventSubTransportMode ParseWorkspaceMode(string? rawOverride) => string.IsNullOrWhiteSpace(rawOverride)
            ? TwitchEventSubTransportMode.Auto
            : rawOverride.Trim().ToUpperInvariant() switch
            {
                "WEBSOCKET" => TwitchEventSubTransportMode.WebSocket,
                "WEBHOOK" => TwitchEventSubTransportMode.Webhook,
                _ => TwitchEventSubTransportMode.Auto,
            };

    /// <summary>
    /// Parses a root/instance transport override string into any <see cref="TwitchEventSubTransportMode"/> value.
    /// </summary>
    /// <param name="rawOverride">The raw override string from instance settings.</param>
    /// <returns>The parsed <see cref="TwitchEventSubTransportMode"/>, defaulting to <see cref="TwitchEventSubTransportMode.Auto"/>.</returns>
    public static TwitchEventSubTransportMode ParseRootMode(string? rawOverride) =>
        !string.IsNullOrWhiteSpace(rawOverride)
        && Enum.TryParse(rawOverride.Trim(), ignoreCase: true, out TwitchEventSubTransportMode parsed)
        && Enum.IsDefined(parsed)
            ? parsed
            : TwitchEventSubTransportMode.Auto;

    /// <summary>
    /// Formats a concrete <see cref="TwitchEventSubTransportMode"/> as a user-facing label.
    /// </summary>
    /// <param name="mode">The transport mode.</param>
    /// <returns>A human-readable transport name.</returns>
    public static string FormatDisplayLabel(TwitchEventSubTransportMode mode) => mode switch
    {
        TwitchEventSubTransportMode.Webhook => "Direct Webhook",
        TwitchEventSubTransportMode.ConduitWebSocket => "Conduit WebSocket",
        TwitchEventSubTransportMode.ConduitWebhook => "Conduit Webhook",
        TwitchEventSubTransportMode.Auto => throw new NotImplementedException(),
        TwitchEventSubTransportMode.WebSocket => throw new NotImplementedException(),
        _ => "Direct WebSocket",
    };

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Evaluates an explicit root application transport override and falls back to WebSocket if prerequisites are missing.
    /// </summary>
    /// <param name="context">The transport evaluation context.</param>
    /// <param name="rootMode">The requested root override mode.</param>
    /// <param name="hasValidHttpsWebhook">Whether a valid public HTTPS port-443 webhook base URL is configured.</param>
    /// <returns>The resolved <see cref="TwitchEventSubTransportResolution"/>.</returns>
    private TwitchEventSubTransportResolution ResolveExplicitRootMode(
        TwitchEventSubTransportContext context,
        TwitchEventSubTransportMode rootMode,
        bool hasValidHttpsWebhook)
    {
        switch (rootMode)
        {
            case TwitchEventSubTransportMode.WebSocket:
                return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: false, fallbackReason: null);

            case TwitchEventSubTransportMode.Webhook:
                if (!context.HasAppAccessToken)
                {
                    const string reason = "Direct Webhook override requires an App Access Token.";
                    LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, nameof(TwitchEventSubTransportMode.Webhook), reason);
                    return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
                }

                if (!hasValidHttpsWebhook)
                {
                    const string reason = "Direct Webhook override requires a valid public HTTPS base URL on port 443.";
                    LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, nameof(TwitchEventSubTransportMode.Webhook), reason);
                    return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
                }

                return CreateResolution(TwitchEventSubTransportMode.Webhook, fellBack: false, fallbackReason: null);

            case TwitchEventSubTransportMode.ConduitWebSocket:
                if (!context.HasAppAccessToken)
                {
                    const string reason = "Conduit WebSocket override requires an App Access Token.";
                    LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, nameof(TwitchEventSubTransportMode.ConduitWebSocket), reason);
                    return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
                }

                return CreateResolution(TwitchEventSubTransportMode.ConduitWebSocket, fellBack: false, fallbackReason: null);

            case TwitchEventSubTransportMode.ConduitWebhook:
                if (!context.HasAppAccessToken)
                {
                    const string reason = "Conduit Webhook override requires an App Access Token.";
                    LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, nameof(TwitchEventSubTransportMode.ConduitWebhook), reason);
                    return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
                }

                if (!hasValidHttpsWebhook)
                {
                    const string reason = "Conduit Webhook override requires a valid public HTTPS base URL on port 443.";
                    LogFallbackToWebSocket(this._logger, context.ClientId, context.WorkspaceId, nameof(TwitchEventSubTransportMode.ConduitWebhook), reason);
                    return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: true, fallbackReason: reason);
                }

                return CreateResolution(TwitchEventSubTransportMode.ConduitWebhook, fellBack: false, fallbackReason: null);
            case TwitchEventSubTransportMode.Auto:
            default:
                return CreateResolution(TwitchEventSubTransportMode.WebSocket, fellBack: false, fallbackReason: null);
        }
    }

    /// <summary>
    /// Constructs a <see cref="TwitchEventSubTransportResolution"/> with derived conduit and webhook flags.
    /// </summary>
    /// <param name="mode">The resolved concrete transport mode.</param>
    /// <param name="fellBack">Whether fallback occurred.</param>
    /// <param name="fallbackReason">Optional fallback explanation.</param>
    /// <returns>The constructed resolution record.</returns>
    private static TwitchEventSubTransportResolution CreateResolution(
        TwitchEventSubTransportMode mode,
        bool fellBack,
        string? fallbackReason) =>
        new(
            Mode: mode,
            UsesConduit: mode is TwitchEventSubTransportMode.ConduitWebSocket or TwitchEventSubTransportMode.ConduitWebhook,
            UsesWebhook: mode is TwitchEventSubTransportMode.Webhook or TwitchEventSubTransportMode.ConduitWebhook,
            FellBackToWebSocket: fellBack,
            FallbackReason: fallbackReason);

    /// <summary>
    /// Logs a warning when a requested transport override falls back to WebSocket due to missing prerequisites.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="requestedMode">The requested transport mode name.</param>
    /// <param name="reason">The missing prerequisite reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch EventSub transport override '{RequestedMode}' for client '{ClientId}' (workspace {WorkspaceId}) fell back to WebSocket: {Reason}")]
    private static partial void LogFallbackToWebSocket(
        ILogger logger,
        string clientId,
        Guid workspaceId,
        string requestedMode,
        string reason);

    #endregion Private Methods
}
