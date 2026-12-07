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

using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Raffles;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a multi-instance raffle or ticket giveaway within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceRaffle
{
    /// <summary>
    /// Gets or sets the unique raffle identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable title of the raffle or giveaway.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the unique workspace-scoped normalized slug identifying this raffle.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this raffle is the active primary raffle for bare <c>!raffle</c> and <c>!ticket</c> commands.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle status of this raffle instance.
    /// </summary>
    public EngagementInstanceStatus Status { get; set; } = EngagementInstanceStatus.Draft;

    /// <summary>
    /// Gets or sets the optional chat entry keyword for entering this raffle directly in chat.
    /// </summary>
    public string? Keyword { get; set; }

    /// <summary>
    /// Gets or sets the serialized <see cref="EngagementEligibilityRules"/> JSON payload.
    /// </summary>
    public string EligibilityRulesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the canonical loyalty points cost charged per purchased entry (<c>0</c> for free raffles).
    /// </summary>
    public long EntryCostPoints { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of purchased entries allowed per canonical viewer (<c>&gt;= 1</c>).
    /// </summary>
    public int MaxEntriesPerViewer { get; set; } = 1;

    /// <summary>
    /// Gets or sets the optional upper cap on effective tickets (purchased plus bonus) per canonical viewer.
    /// </summary>
    public int? MaxTotalTicketsPerViewer { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether purchased points are refunded to entrants when canceled before any winner is drawn.
    /// </summary>
    public bool RefundOnCancelBeforeDraw { get; set; } = true;

    /// <summary>
    /// Gets or sets how multiple matching ticket weight rules are combined for a viewer.
    /// </summary>
    public RaffleWeightStackingMode WeightStackingMode { get; set; } = RaffleWeightStackingMode.HighestMatch;

    /// <summary>
    /// Gets or sets the serialized JSON array of <see cref="RaffleWeightRule"/> definitions.
    /// </summary>
    public string WeightRulesJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets a value indicating whether a drawn winner's entry is removed from the pool for subsequent draws or rerolls in this raffle.
    /// </summary>
    public bool RemoveWinnerOnRedraw { get; set; } = true;

    /// <summary>
    /// Gets or sets the number of hours after winning another raffle during which a viewer is excluded from winning again (<c>0</c> disables time cooldown).
    /// </summary>
    public int RepeatWinnerCooldownHours { get; set; }

    /// <summary>
    /// Gets or sets the number of most recent prior raffles with winners during which a viewer is excluded from winning again (<c>0</c> disables raffle-count cooldown).
    /// </summary>
    public int RepeatWinnerCooldownRaffles { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether cross-raffle repeat-winner cooldown exclusions are bypassed for this raffle.
    /// </summary>
    public bool AllowRepeatWinnersOverride { get; set; }

    /// <summary>
    /// Gets or sets the duration in seconds for the cross-platform Live Winner Chat Catch window after drawing a winner.
    /// </summary>
    public int WinnerClaimTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the optional auto-close countdown duration in seconds applied when opened.
    /// </summary>
    public int? AutoCloseDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC deadline at which the open raffle automatically closes, or <see langword="null"/> when paused or unconfigured.
    /// </summary>
    public DateTimeOffset? ClosesAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the remaining countdown seconds preserved while the raffle is <see cref="EngagementInstanceStatus.Locked"/>.
    /// </summary>
    public int? PausedRemainingSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional number of seconds prior to <see cref="ClosesAtUtc"/> when a close warning announcement is dispatched.
    /// </summary>
    public int? WarningBeforeCloseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the close warning announcement was sent, preventing duplicate warnings.
    /// </summary>
    public DateTimeOffset? CloseWarningSentAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a chat summary announcement is sent when this raffle closes automatically.
    /// </summary>
    public bool AnnounceOnAutoClose { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when the raffle was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the raffle was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the raffle was closed, if closed.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }

    /// <summary>
    /// Gets the viewer ticket entries belonging to this raffle.
    /// </summary>
    public ICollection<WorkspaceRaffleEntry> Entries { get; } = [];

    /// <summary>
    /// Gets the drawn winner records belonging to this raffle.
    /// </summary>
    public ICollection<WorkspaceRaffleWinner> Winners { get; } = [];
}

