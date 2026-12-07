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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Polls;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IPollStore"/>.
/// </summary>
public sealed class PollStore : IPollStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="PollStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public PollStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll?> GetByIdAsync(
        Guid workspaceId,
        Guid pollId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspacePoll> query = ApplyDetailsInclude(db.WorkspacePolls, includeDetails);

            WorkspacePoll? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == pollId), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : ClonePoll(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "poll");

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspacePoll> query = ApplyDetailsInclude(db.WorkspacePolls, includeDetails);

            WorkspacePoll? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Slug == normalizedSlug), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : ClonePoll(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspacePoll> query = ApplyDetailsInclude(db.WorkspacePolls, includeDetails);

            WorkspacePoll? entity = await query
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && x.IsPrimary
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)),
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : ClonePoll(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspacePoll> query = db.WorkspacePolls
                .Where(x => x.WorkspaceId == workspaceId);

            if (!includeClosed)
            {
                query = query.Where(static x => x.Status != EngagementInstanceStatus.Closed);
            }

            query = ApplyDetailsInclude(query, includeDetails);

            List<WorkspacePoll> entities = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entities
                .OrderByDescending(static x => x.IsPrimary)
                .ThenBy(static x => x.Status)
                .ThenByDescending(static x => x.CreatedAtUtc)
                .Select(x => ClonePoll(x, includeDetails))];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspacePolls
                .Where(x => x.WorkspaceId == workspaceId)
                .Select(static x => x.Slug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> CountActiveAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspacePolls
                .CountAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> UpsertPollAsync(
        WorkspacePoll poll,
        bool replaceOptions = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(poll);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                bool isActivePrimary = poll.IsPrimary
                    && (poll.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked);

                if (isActivePrimary)
                {
                    List<WorkspacePoll> otherPrimaries = await db.WorkspacePolls
                        .AsTracking()
                        .Where(x => (x.WorkspaceId == poll.WorkspaceId)
                            && (x.Id != poll.Id)
                            && x.IsPrimary
                            && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    foreach (WorkspacePoll other in otherPrimaries)
                    {
                        other.IsPrimary = false;
                        other.RequireCommandToVote = true;
                        other.UpdatedAtUtc = poll.UpdatedAtUtc;
                    }
                }

                WorkspacePoll? existing = await ApplyDetailsInclude(db.WorkspacePolls.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == poll.WorkspaceId) && (x.Id == poll.Id), cancellationToken)
                    .ConfigureAwait(false);

                WorkspacePoll persisted;
                if (existing is null)
                {
                    persisted = ClonePoll(poll, includeDetails: false);
                    if (persisted.Id == Guid.Empty)
                    {
                        persisted.Id = Guid.CreateVersion7();
                    }

                    foreach (WorkspacePollOption option in poll.Options.OrderBy(static o => o.OptionNumber))
                    {
                        WorkspacePollOption optionClone = CloneOption(option);
                        optionClone.PollId = persisted.Id;
                        optionClone.WorkspaceId = persisted.WorkspaceId;
                        if (optionClone.Id == Guid.Empty)
                        {
                            optionClone.Id = Guid.CreateVersion7();
                        }

                        persisted.Options.Add(optionClone);
                    }

                    _ = db.WorkspacePolls.Add(persisted);
                }
                else
                {
                    CopyPollProperties(poll, existing);
                    if (replaceOptions)
                    {
                        SynchronizeTrackedOptions(db, existing, poll.Options);
                    }

                    persisted = existing;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return ClonePoll(persisted, includeDetails: true);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll?> SetPrimaryAsync(
        Guid workspaceId,
        Guid pollId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspacePoll? target = await ApplyDetailsInclude(db.WorkspacePolls.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == pollId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return null;
                }

                List<WorkspacePoll> otherPrimaries = await db.WorkspacePolls
                    .AsTracking()
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.Id != pollId)
                        && x.IsPrimary
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspacePoll other in otherPrimaries)
                {
                    other.IsPrimary = false;
                    other.RequireCommandToVote = true;
                    other.UpdatedAtUtc = updatedAtUtc;
                }

                target.IsPrimary = true;
                target.UpdatedAtUtc = updatedAtUtc;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return ClonePoll(target, includeDetails: true);
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask ReplaceViewerVotesAsync(
        Guid pollId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        IReadOnlyList<WorkspacePollVote> newVotes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newVotes);

        string normalizedPlatform = string.IsNullOrWhiteSpace(platformId)
            ? string.Empty
            : platformId.Trim().ToLowerInvariant();
        string normalizedUserId = string.IsNullOrWhiteSpace(platformUserId)
            ? string.Empty
            : platformUserId.Trim().ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                List<WorkspacePollVote> existing = await db.WorkspacePollVotes
                    .AsTracking()
                    .Where(v => (v.PollId == pollId)
                        && ((v.ViewerProfileId == viewerProfileId)
                            || (!string.IsNullOrEmpty(normalizedPlatform)
                                && !string.IsNullOrEmpty(normalizedUserId)
                                && (v.PlatformId == normalizedPlatform)
                                && (v.PlatformUserId == normalizedUserId))))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (existing.Count > 0)
                {
                    db.WorkspacePollVotes.RemoveRange(existing);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                foreach (WorkspacePollVote vote in newVotes)
                {
                    WorkspacePollVote clone = CloneVote(vote);
                    if (clone.Id == Guid.Empty)
                    {
                        clone.Id = Guid.CreateVersion7();
                    }

                    _ = db.WorkspacePollVotes.Add(clone);
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll?> ResetVotesAsync(
        Guid workspaceId,
        Guid pollId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspacePoll? target = await ApplyDetailsInclude(db.WorkspacePolls.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == pollId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return null;
                }

                if (target.Votes.Count > 0)
                {
                    db.WorkspacePollVotes.RemoveRange(target.Votes);
                    target.Votes.Clear();
                }

                target.UpdatedAtUtc = updatedAtUtc;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return ClonePoll(target, includeDetails: true);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeletePollAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspacePoll? target = await ApplyDetailsInclude(db.WorkspacePolls.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == pollId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return false;
                }

                // Remove votes explicitly before options/poll so NoAction FK on OptionId never fails on SQLite or SQL Server.
                if (target.Votes.Count > 0)
                {
                    db.WorkspacePollVotes.RemoveRange(target.Votes);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                _ = db.WorkspacePolls.Remove(target);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspacePoll>> GetOpenPollsWithDueTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Filter DateTimeOffset deadlines client-side because EF Core SQLite cannot translate DateTimeOffset ordering comparisons.
            List<WorkspacePoll> openWithDeadline = await ApplyDetailsInclude(
                    db.WorkspacePolls.Where(static x => (x.Status == EngagementInstanceStatus.Open) && (x.ClosesAtUtc != null)),
                    includeDetails: true)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspacePoll> due = [];
            foreach (WorkspacePoll poll in openWithDeadline)
            {
                DateTimeOffset closesAt = poll.ClosesAtUtc!.Value;
                bool isExpired = closesAt <= utcNow;
                bool warningDue = poll.WarningBeforeCloseSeconds is > 0
                    && !poll.CloseWarningSentAtUtc.HasValue
                    && (closesAt - utcNow) > TimeSpan.Zero
                    && (closesAt - utcNow) <= TimeSpan.FromSeconds(poll.WarningBeforeCloseSeconds.Value);

                if (isExpired || warningDue)
                {
                    due.Add(ClonePoll(poll, includeDetails: true));
                }
            }

            return due;
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<bool> HasActiveVoteAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        bool hasProfileId = viewerProfileId != Guid.Empty;
        string normalizedPlatform = string.IsNullOrWhiteSpace(platformId)
            ? string.Empty
            : platformId.Trim().ToLowerInvariant();
        string normalizedUserId = string.IsNullOrWhiteSpace(platformUserId)
            ? string.Empty
            : platformUserId.Trim().ToLowerInvariant();
        bool hasPlatformIdentity = !string.IsNullOrEmpty(normalizedPlatform) && !string.IsNullOrEmpty(normalizedUserId);

        if (!hasProfileId && !hasPlatformIdentity)
        {
            return false;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await (
                from vote in db.WorkspacePollVotes
                join poll in db.WorkspacePolls on vote.PollId equals poll.Id
                where (vote.WorkspaceId == workspaceId)
                    && ((poll.Status == EngagementInstanceStatus.Open) || (poll.Status == EngagementInstanceStatus.Locked))
                    && ((hasProfileId && (vote.ViewerProfileId == viewerProfileId))
                        || (hasPlatformIdentity
                            && (vote.PlatformId == normalizedPlatform)
                            && (vote.PlatformUserId == normalizedUserId)))
                select vote.Id)
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Applies split-query includes for <see cref="WorkspacePoll.Options"/> and <see cref="WorkspacePoll.Votes"/> when requested.
    /// </summary>
    private static IQueryable<WorkspacePoll> ApplyDetailsInclude(
        IQueryable<WorkspacePoll> query,
        bool includeDetails) =>
        includeDetails
            ? query.Include(static x => x.Options).Include(static x => x.Votes).AsSplitQuery()
            : query;

    /// <summary>
    /// Synchronizes tracked poll options with incoming option definitions, preserving option IDs for matching <see cref="WorkspacePollOption.OptionNumber"/>.
    /// </summary>
    private static void SynchronizeTrackedOptions(
        StreamActionsDbContext db,
        WorkspacePoll trackedPoll,
        ICollection<WorkspacePollOption> incomingOptions)
    {
        Dictionary<int, WorkspacePollOption> existingByNumber = trackedPoll.Options.ToDictionary(static o => o.OptionNumber);
        List<WorkspacePollOption> orderedIncoming = [.. incomingOptions.OrderBy(static o => o.OptionNumber)];
        HashSet<int> incomingNumbers = [.. orderedIncoming.Select(static o => o.OptionNumber)];

        List<WorkspacePollOption> toRemove = [.. trackedPoll.Options.Where(o => !incomingNumbers.Contains(o.OptionNumber))];
        if (toRemove.Count > 0)
        {
            HashSet<Guid> removedOptionIds = [.. toRemove.Select(static o => o.Id)];
            List<WorkspacePollVote> staleVotes = [.. trackedPoll.Votes.Where(v => removedOptionIds.Contains(v.OptionId))];
            if (staleVotes.Count > 0)
            {
                db.WorkspacePollVotes.RemoveRange(staleVotes);
                foreach (WorkspacePollVote stale in staleVotes)
                {
                    _ = trackedPoll.Votes.Remove(stale);
                }
            }

            foreach (WorkspacePollOption removed in toRemove)
            {
                _ = trackedPoll.Options.Remove(removed);
                _ = db.WorkspacePollOptions.Remove(removed);
            }
        }

        foreach (WorkspacePollOption incoming in orderedIncoming)
        {
            if (existingByNumber.TryGetValue(incoming.OptionNumber, out WorkspacePollOption? existing))
            {
                existing.Label = incoming.Label;
                existing.NormalizedLabel = incoming.NormalizedLabel;
            }
            else
            {
                WorkspacePollOption created = CloneOption(incoming);
                created.PollId = trackedPoll.Id;
                created.WorkspaceId = trackedPoll.WorkspaceId;
                if (created.Id == Guid.Empty)
                {
                    created.Id = Guid.CreateVersion7();
                }

                trackedPoll.Options.Add(created);
                _ = db.WorkspacePollOptions.Add(created);
            }
        }
    }

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/> with options ordered by <see cref="WorkspacePollOption.OptionNumber"/>.
    /// </summary>
    private static WorkspacePoll ClonePoll(WorkspacePoll source, bool includeDetails)
    {
        WorkspacePoll clone = new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Title = source.Title,
            Slug = source.Slug,
            IsPrimary = source.IsPrimary,
            Status = source.Status,
            EligibilityRulesJson = source.EligibilityRulesJson,
            AllowVoteChange = source.AllowVoteChange,
            RequireCommandToVote = source.RequireCommandToVote,
            CustomVotingCommand = source.CustomVotingCommand,
            MaxChoices = source.MaxChoices,
            AllowOptionTextVoting = source.AllowOptionTextVoting,
            AutoCloseDurationSeconds = source.AutoCloseDurationSeconds,
            ClosesAtUtc = source.ClosesAtUtc,
            PausedRemainingSeconds = source.PausedRemainingSeconds,
            WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds,
            CloseWarningSentAtUtc = source.CloseWarningSentAtUtc,
            AnnounceOnAutoClose = source.AnnounceOnAutoClose,
            ResultsVisibility = source.ResultsVisibility,
            DisplayType = source.DisplayType,
            ShowVoteCount = source.ShowVoteCount,
            ShowVotePercent = source.ShowVotePercent,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
            ClosedAtUtc = source.ClosedAtUtc,
        };

        if (includeDetails)
        {
            foreach (WorkspacePollOption option in source.Options.OrderBy(static o => o.OptionNumber))
            {
                clone.Options.Add(CloneOption(option));
            }

            foreach (WorkspacePollVote vote in source.Votes.OrderBy(static v => v.VotedAtUtc))
            {
                clone.Votes.Add(CloneVote(vote));
            }
        }

        return clone;
    }

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    private static WorkspacePollOption CloneOption(WorkspacePollOption source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        PollId = source.PollId,
        OptionNumber = source.OptionNumber,
        Label = source.Label,
        NormalizedLabel = source.NormalizedLabel,
    };

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    private static WorkspacePollVote CloneVote(WorkspacePollVote source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        PollId = source.PollId,
        OptionId = source.OptionId,
        ViewerProfileId = source.ViewerProfileId,
        PlatformId = source.PlatformId,
        PlatformUserId = source.PlatformUserId,
        DisplayName = source.DisplayName,
        VotedAtUtc = source.VotedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    /// <summary>
    /// Copies mutable scalar poll properties from <paramref name="source"/> onto <paramref name="target"/>.
    /// </summary>
    private static void CopyPollProperties(WorkspacePoll source, WorkspacePoll target)
    {
        target.Title = source.Title;
        target.Slug = source.Slug;
        target.IsPrimary = source.IsPrimary;
        target.Status = source.Status;
        target.EligibilityRulesJson = source.EligibilityRulesJson;
        target.AllowVoteChange = source.AllowVoteChange;
        target.RequireCommandToVote = source.RequireCommandToVote;
        target.CustomVotingCommand = source.CustomVotingCommand;
        target.MaxChoices = source.MaxChoices;
        target.AllowOptionTextVoting = source.AllowOptionTextVoting;
        target.AutoCloseDurationSeconds = source.AutoCloseDurationSeconds;
        target.ClosesAtUtc = source.ClosesAtUtc;
        target.PausedRemainingSeconds = source.PausedRemainingSeconds;
        target.WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds;
        target.CloseWarningSentAtUtc = source.CloseWarningSentAtUtc;
        target.AnnounceOnAutoClose = source.AnnounceOnAutoClose;
        target.ResultsVisibility = source.ResultsVisibility;
        target.DisplayType = source.DisplayType;
        target.ShowVoteCount = source.ShowVoteCount;
        target.ShowVotePercent = source.ShowVotePercent;
        target.UpdatedAtUtc = source.UpdatedAtUtc;
        target.ClosedAtUtc = source.ClosedAtUtc;
    }
}
