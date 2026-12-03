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

namespace StreamActions.Core.Events;

/// <summary>
/// Categorizes the final disposition of a processed channel point redemption.
/// </summary>
public enum ChannelPointRedemptionOutcome
{
    /// <summary>
    /// All checks, handlers, and routines succeeded and the redemption was marked fulfilled.
    /// </summary>
    Fulfilled = 0,

    /// <summary>
    /// A pre-check (live status, permission, or custom predicate) failed and the redemption was canceled/refunded.
    /// </summary>
    CanceledPreCheckFailed = 1,

    /// <summary>
    /// Global or per-user cooldown was active and the redemption was canceled/refunded.
    /// </summary>
    CanceledCooldownActive = 2,

    /// <summary>
    /// An <see cref="IChannelPointRedemptionHandler"/> rejected the redemption and it was canceled/refunded.
    /// </summary>
    CanceledHandlerRejected = 3,

    /// <summary>
    /// The template routine evaluated <c>{cancel}</c> or failed (for example, an external <c>{api}</c> failure) and the redemption was canceled/refunded.
    /// </summary>
    CanceledTemplateFailed = 4,

    /// <summary>
    /// The Action Block routine failed and the redemption was canceled/refunded.
    /// </summary>
    CanceledActionFlowFailed = 5,

    /// <summary>
    /// An unexpected exception occurred during processing and the redemption was canceled/refunded.
    /// </summary>
    CanceledException = 6,
}

/// <summary>
/// Optional routine, pre-check, and cooldown settings applied when processing a channel point redemption.
/// </summary>
/// <param name="Template">Optional <c>{tag}</c> template evaluated with <see cref="ChannelPointRedemptionContext"/> bound.</param>
/// <param name="ActionTaskId">Optional Action Block task identifier executed via <see cref="IActionFlowRunner"/>.</param>
/// <param name="ActionTaskOverride">Optional in-memory Action Block task executed via <see cref="IActionFlowRunner"/>.</param>
/// <param name="RequireStreamLive">Whether the workspace stream must be live to fulfill the redemption.</param>
/// <param name="RequiredPermissionKey">Optional permission key required for the redeeming user.</param>
/// <param name="GlobalCooldownSeconds">Optional global cooldown in seconds applied per reward bucket.</param>
/// <param name="UserCooldownSeconds">Optional per-user cooldown in seconds applied per reward bucket.</param>
/// <param name="CooldownScopeKey">Optional cooldown bucket key override; defaults to <c>cp_reward:&lt;rewardId&gt;</c>.</param>
/// <param name="PreCheckAsync">Optional custom asynchronous pre-check returning <see langword="true"/> to proceed or <see langword="false"/> to auto-refund.</param>
/// <param name="DispatchTemplateReply">Whether non-empty template output is sent to chat via <see cref="IOutboundChatDispatcher"/>.</param>
public sealed record ChannelPointRedemptionProcessingOptions(
    string? Template = null,
    Guid? ActionTaskId = null,
    WorkspaceActionBlockTask? ActionTaskOverride = null,
    bool RequireStreamLive = false,
    string? RequiredPermissionKey = null,
    int GlobalCooldownSeconds = 0,
    int UserCooldownSeconds = 0,
    string? CooldownScopeKey = null,
    Func<ChannelPointRedemptionRequestedEvent, CancellationToken, ValueTask<bool>>? PreCheckAsync = null,
    bool DispatchTemplateReply = true);

/// <summary>
/// Represents the outcome of processing a channel point redemption through pre-checks, cooldowns, handlers, routines, and platform status update.
/// </summary>
/// <param name="Fulfilled"><see langword="true"/> when fulfilled; <see langword="false"/> when canceled/refunded.</param>
/// <param name="PlatformStatusUpdated"><see langword="true"/> when a matching <see cref="IChannelPointRedemptionUpdater"/> accepted the status update.</param>
/// <param name="Outcome">The categorized lifecycle outcome.</param>
/// <param name="RenderedReply">Optional rendered template message.</param>
/// <param name="Reason">Optional diagnostic or cancellation reason.</param>
public sealed record ChannelPointRedemptionLifecycleResult(
    bool Fulfilled,
    bool PlatformStatusUpdated,
    ChannelPointRedemptionOutcome Outcome,
    string? RenderedReply = null,
    string? Reason = null);

/// <summary>
/// Coordinates channel point redemption pre-checks, cooldowns, custom extension handlers, template/Action Block routines,
/// and automatic fulfillment or refund status updates on the origin platform.
/// </summary>
public interface IChannelPointRedemptionLifecycleService
{
    /// <summary>
    /// Processes a channel point redemption and updates its status to fulfilled or canceled (auto-refund) via <see cref="IChannelPointRedemptionUpdater"/>.
    /// </summary>
    /// <param name="redemption">The channel point redemption event.</param>
    /// <param name="options">Optional routine, pre-check, and cooldown configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ChannelPointRedemptionLifecycleResult"/> describing the final disposition.</returns>
    ValueTask<ChannelPointRedemptionLifecycleResult> ProcessRedemptionAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        ChannelPointRedemptionProcessingOptions? options = null,
        CancellationToken cancellationToken = default);
}
