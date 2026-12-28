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

using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Web.Overlays;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Defines strongly-typed client callbacks pushed by <see cref="OverlayHub"/> to connected browser-source overlay renderers.
/// </summary>
public interface IOverlayClient
{
    /// <summary>
    /// Notifies connected renderers that an overlay definition or style was saved so they can hot-reload via <see cref="OverlayHub.GetOverlaySnapshotAsync"/>.
    /// </summary>
    /// <param name="overlayId">The updated overlay identifier.</param>
    /// <param name="newRevision">The newly committed optimistic concurrency revision.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous notification.</returns>
    Task OverlayUpdated(Guid overlayId, int newRevision);

    /// <summary>
    /// Dispatches a media/text alert item for playback on connected overlay renderers.
    /// </summary>
    /// <param name="alert">The alert dispatch payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous dispatch.</returns>
    Task OnOverlayAlertAsync(OverlayAlertDispatchDto alert);

    /// <summary>
    /// Dispatches a text-only alert banner for playback on connected overlay renderers.
    /// </summary>
    /// <param name="alert">The text alert dispatch payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous dispatch.</returns>
    Task OnOverlayAlertTextAsync(OverlayAlertTextDispatchDto alert);

    /// <summary>
    /// Dispatches a soundboard audio hook for playback on connected overlay renderers.
    /// </summary>
    /// <param name="sound">The soundboard dispatch payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous dispatch.</returns>
    Task OnOverlaySoundAsync(OverlaySoundDispatchDto sound);

    /// <summary>
    /// Forwards an <see cref="OverlayControlEvent"/> (such as layer visibility, component toggle, or skip alert) to connected renderers.
    /// </summary>
    /// <param name="controlEvent">The control event payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnOverlayControlAsync(OverlayControlEvent controlEvent);

    /// <summary>
    /// Forwards a raid/shoutout highlight clip trigger (<see cref="OverlayClipTriggerEvent"/>) to connected renderers.
    /// </summary>
    /// <param name="clipTrigger">The clip trigger payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnOverlayClipTriggerAsync(OverlayClipTriggerEvent clipTrigger);

    /// <summary>
    /// Notifies connected renderers that workspace localization settings (<c>BotCulture</c> or <c>TimeZoneId</c>) changed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="botCulture">The updated BCP-47 culture tag.</param>
    /// <param name="direction">The resolved writing direction (<c>ltr</c> or <c>rtl</c>).</param>
    /// <param name="timeZoneId">The updated timezone identifier.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnWorkspaceLocalizationUpdatedAsync(Guid workspaceId, string botCulture, string direction, string timeZoneId);

    /// <summary>
    /// Forwards a live countdown timer update snapshot to connected renderers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The countdown timer identifier.</param>
    /// <param name="changeType">The timer change classification.</param>
    /// <param name="snapshot">The updated timer snapshot, or <see langword="null"/> when deleted.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnCountdownTimerChangedAsync(Guid workspaceId, Guid timerId, string changeType, OverlayCountdownTimerDto? snapshot);

    /// <summary>
    /// Forwards a live counter update event to connected renderers.
    /// </summary>
    /// <param name="counterEvent">The counter update event.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnCounterUpdatedAsync(CounterUpdatedEvent counterEvent);

    /// <summary>
    /// Forwards a live poll update event to connected renderers.
    /// </summary>
    /// <param name="pollEvent">The poll update event.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnPollUpdatedAsync(PollUpdatedEvent pollEvent);

    /// <summary>
    /// Forwards a live viewer queue update event to connected renderers.
    /// </summary>
    /// <param name="queueEvent">The viewer queue update event.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnViewerQueueUpdatedAsync(ViewerQueueUpdatedEvent queueEvent);

    /// <summary>
    /// Forwards a live raffle/giveaway update event to connected renderers.
    /// </summary>
    /// <param name="raffleEvent">The raffle update event.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnRaffleUpdatedAsync(RaffleUpdatedEvent raffleEvent);

    /// <summary>
    /// Forwards a metadata-only song queue update event to connected renderers.
    /// </summary>
    /// <param name="songEvent">The song queue update event.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnSongQueueUpdatedAsync(SongQueueUpdatedEvent songEvent);

    /// <summary>
    /// Dispatches a Flying Emotes particle burst to connected renderers.
    /// </summary>
    /// <param name="emoteBurst">The emote burst payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnEmoteBurstAsync(OverlayEmoteBurstEvent emoteBurst);

    /// <summary>
    /// Forwards an overlay physics cup drop, configuration, or clear update to connected renderers.
    /// </summary>
    /// <param name="cupUpdated">The cup update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnCupUpdatedAsync(OverlayCupUpdatedEvent cupUpdated);

    /// <summary>
    /// Forwards a live goal bar progress update to connected renderers.
    /// </summary>
    /// <param name="goalEvent">The goal bar update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    Task OnGoalBarUpdatedAsync(OverlayGoalBarUpdatedEvent goalEvent);
}
