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

namespace StreamActions.Abstractions.Messaging;

/// <summary>
/// Specifies the action taken by an <see cref="IOutboundChatInterceptor"/> for a targeted outbound chat message.
/// </summary>
public enum OutboundChatInterceptionAction
{
    /// <summary>
    /// Allows the outbound message to continue unchanged.
    /// </summary>
    Allow = 0,

    /// <summary>
    /// Replaces the outbound message text with <see cref="OutboundChatInterceptionResult.ModifiedMessage"/> and continues processing.
    /// </summary>
    Modify = 1,

    /// <summary>
    /// Cancels normal chat delivery because the interceptor handled or redirected the message (or simulated a dry-run redirect).
    /// </summary>
    Cancel = 2,

    /// <summary>
    /// Rejects the outbound message and blocks normal chat delivery due to policy, authorization, or validation failure.
    /// </summary>
    Reject = 3,
}

/// <summary>
/// Context passed to <see cref="IOutboundChatInterceptor.InterceptAsync"/> for a single resolved target platform and channel.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier associated with the outbound message.</param>
/// <param name="TargetPlatformId">The resolved destination platform identifier.</param>
/// <param name="TargetChannelId">The resolved destination channel identifier.</param>
/// <param name="Message">The current outbound message text (which may have been modified by an earlier interceptor).</param>
/// <param name="OriginalMessage">The original <see cref="OutboundChatMessage"/> being dispatched.</param>
/// <param name="IsSimulcasting">Whether the workspace is currently configured or live across multiple streaming platforms.</param>
/// <param name="IsSinglePlatformTarget">Whether the outbound message is explicitly or uniquely targeted to a single platform (not <see cref="OutboundTargetScope.AllActiveStreamPlatforms"/>).</param>
/// <param name="IsDryRun">Whether the evaluation is occurring during a dry-run preview where side effects must not execute.</param>
/// <param name="Services">Optional scoped service provider for resolving dependencies during interception.</param>
public sealed record OutboundChatInterceptionContext(
    Guid WorkspaceId,
    string TargetPlatformId,
    string TargetChannelId,
    string Message,
    OutboundChatMessage OriginalMessage,
    bool IsSimulcasting,
    bool IsSinglePlatformTarget,
    bool IsDryRun = false,
    IServiceProvider? Services = null);

/// <summary>
/// Represents the outcome returned by <see cref="IOutboundChatInterceptor.InterceptAsync"/>.
/// </summary>
/// <param name="Action">The interception decision.</param>
/// <param name="ModifiedMessage">The replacement message text when <paramref name="Action"/> is <see cref="OutboundChatInterceptionAction.Modify"/>.</param>
/// <param name="Summary">Optional human-readable summary or rejection reason.</param>
/// <param name="InterceptorId">Optional identifier of the interceptor that produced this result.</param>
public sealed record OutboundChatInterceptionResult(
    OutboundChatInterceptionAction Action,
    string? ModifiedMessage = null,
    string? Summary = null,
    string? InterceptorId = null)
{
    /// <summary>
    /// Creates an <see cref="OutboundChatInterceptionAction.Allow"/> result.
    /// </summary>
    /// <param name="summary">Optional summary note.</param>
    /// <param name="interceptorId">Optional interceptor identifier.</param>
    /// <returns>An <see cref="OutboundChatInterceptionResult"/> allowing delivery unchanged.</returns>
    public static OutboundChatInterceptionResult Allow(string? summary = null, string? interceptorId = null) =>
        new(OutboundChatInterceptionAction.Allow, ModifiedMessage: null, Summary: summary, InterceptorId: interceptorId);

    /// <summary>
    /// Creates an <see cref="OutboundChatInterceptionAction.Modify"/> result replacing the message text.
    /// </summary>
    /// <param name="modifiedMessage">The modified outbound message text.</param>
    /// <param name="summary">Optional summary describing the modification.</param>
    /// <param name="interceptorId">Optional interceptor identifier.</param>
    /// <returns>An <see cref="OutboundChatInterceptionResult"/> carrying the modified message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="modifiedMessage"/> is <see langword="null"/>.</exception>
    public static OutboundChatInterceptionResult Modify(string modifiedMessage, string? summary = null, string? interceptorId = null)
    {
        ArgumentNullException.ThrowIfNull(modifiedMessage);
        return new(OutboundChatInterceptionAction.Modify, ModifiedMessage: modifiedMessage, Summary: summary, InterceptorId: interceptorId);
    }

    /// <summary>
    /// Creates an <see cref="OutboundChatInterceptionAction.Cancel"/> result suppressing chat delivery after handling or redirecting.
    /// </summary>
    /// <param name="summary">Optional summary describing why delivery was canceled or redirected.</param>
    /// <param name="interceptorId">Optional interceptor identifier.</param>
    /// <returns>An <see cref="OutboundChatInterceptionResult"/> canceling chat delivery.</returns>
    public static OutboundChatInterceptionResult Cancel(string? summary = null, string? interceptorId = null) =>
        new(OutboundChatInterceptionAction.Cancel, ModifiedMessage: null, Summary: summary, InterceptorId: interceptorId);

    /// <summary>
    /// Creates an <see cref="OutboundChatInterceptionAction.Reject"/> result blocking chat delivery.
    /// </summary>
    /// <param name="summary">Optional reason why the message was rejected.</param>
    /// <param name="interceptorId">Optional interceptor identifier.</param>
    /// <returns>An <see cref="OutboundChatInterceptionResult"/> rejecting chat delivery.</returns>
    public static OutboundChatInterceptionResult Reject(string? summary = null, string? interceptorId = null) =>
        new(OutboundChatInterceptionAction.Reject, ModifiedMessage: null, Summary: summary, InterceptorId: interceptorId);
}

/// <summary>
/// Intercepts platform-targeted outbound chat messages before chunking, deduplication, rate-limiting, and chat dispatch.
/// </summary>
public interface IOutboundChatInterceptor
{
    /// <summary>
    /// Gets the normalized target platform identifier handled by this interceptor (for example, <c>"twitch"</c>).
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Gets the ascending execution order when multiple interceptors target the same <see cref="PlatformId"/>.
    /// </summary>
    int Order => 0;

    /// <summary>
    /// Evaluates or transforms an outbound chat message for a resolved target platform and channel.
    /// </summary>
    /// <param name="context">The interception context for the target platform channel.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="OutboundChatInterceptionResult"/> decision.</returns>
    ValueTask<OutboundChatInterceptionResult> InterceptAsync(
        OutboundChatInterceptionContext context,
        CancellationToken cancellationToken = default);
}
