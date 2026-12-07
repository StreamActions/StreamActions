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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Polls;

/// <summary>
/// Default implementation of <see cref="IPollService"/> coordinating poll CRUD, lifecycle state transitions,
/// Lock/Unlock timer pausing, command collision validation, cross-platform voting, results visibility,
/// zero-write cloning, and <see cref="IEventBus"/> broadcasts.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollService"/> class.
/// </para>
/// </remarks>
/// <param name="pollStore">Optional poll persistence store.</param>
/// <param name="engagementSettingsStore">Optional engagement settings store for <see cref="WorkspaceEngagementSettings.MaxActivePolls"/>.</param>
/// <param name="eligibilityEvaluator">Optional viewer eligibility evaluator.</param>
/// <param name="collisionChecker">Optional command collision checker for <see cref="WorkspacePoll.CustomVotingCommand"/>.</param>
/// <param name="identityService">Optional viewer identity service for canonical profile resolution.</param>
/// <param name="profileStore">Optional viewer profile store for fallback profile resolution.</param>
/// <param name="eventBus">Optional event bus for publishing <see cref="PollUpdatedEvent"/>.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class PollService(
    IPollStore? pollStore = null,
    IEngagementSettingsStore? engagementSettingsStore = null,
    IEngagementEligibilityEvaluator? eligibilityEvaluator = null,
    IWorkspaceCommandCollisionChecker? collisionChecker = null,
    IViewerIdentityService? identityService = null,
    IViewerProfileStore? profileStore = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : IPollService
{
    /// <summary>
    /// Maximum allowed character length for a poll title.
    /// </summary>
    public const int MaxTitleLength = 200;

    /// <summary>
    /// Maximum allowed character length for an option label.
    /// </summary>
    public const int MaxOptionLabelLength = 160;

    /// <summary>
    /// Maximum allowed character length for a custom voting command trigger.
    /// </summary>
    public const int MaxCustomCommandLength = 64;

    /// <summary>
    /// Separators supported when parsing multi-choice chat vote inputs.
    /// </summary>
    private static readonly char[] _multiChoiceSeparators = [' ', ','];

    /// <summary>
    /// Optional poll persistence store.
    /// </summary>
    private readonly IPollStore? _pollStore = pollStore;

    /// <summary>
    /// Optional engagement settings store.
    /// </summary>
    private readonly IEngagementSettingsStore? _engagementSettingsStore = engagementSettingsStore;

    /// <summary>
    /// Optional viewer eligibility evaluator.
    /// </summary>
    private readonly IEngagementEligibilityEvaluator? _eligibilityEvaluator = eligibilityEvaluator;

    /// <summary>
    /// Optional command collision checker.
    /// </summary>
    private readonly IWorkspaceCommandCollisionChecker? _collisionChecker = collisionChecker;

    /// <summary>
    /// Optional viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional viewer profile store.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional event bus.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-workspace semaphores serializing poll lifecycle and vote mutations.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <inheritdoc/>
    public ValueTask<WorkspacePoll?> GetByIdAsync(
        Guid workspaceId,
        Guid pollId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetByIdAsync(workspaceId, pollId, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspacePoll?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "poll");
        return this.RequireStore().GetBySlugAsync(workspaceId, normalizedSlug, includeDetails, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetPrimaryActiveAsync(workspaceId, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().ListByWorkspaceAsync(workspaceId, includeClosed, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> CreateDraftAsync(
        PollDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ValidateDraftInputs(draft);

        string? normalizedCustomCmd = NormalizeCustomCommand(draft.CustomVotingCommand, nameof(draft));
        List<string> optionLabels = NormalizeOptionLabels(draft.Options);

        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(draft.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (normalizedCustomCmd is not null)
            {
                await this.EnsureNoCommandCollisionAsync(draft.WorkspaceId, normalizedCustomCmd, excludePollId: null, cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(draft.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            string slugSource = string.IsNullOrWhiteSpace(draft.Slug) ? draft.Title : draft.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, existingSlugs, "poll");
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            Guid pollId = Guid.CreateVersion7();

            WorkspacePoll entity = new()
            {
                Id = pollId,
                WorkspaceId = draft.WorkspaceId,
                Title = TrimWithLimit(draft.Title, MaxTitleLength),
                Slug = uniqueSlug,
                IsPrimary = false,
                Status = EngagementInstanceStatus.Draft,
                EligibilityRulesJson = (draft.EligibilityRules ?? new EngagementEligibilityRules()).ToJson(),
                AllowVoteChange = draft.AllowVoteChange,
                RequireCommandToVote = draft.RequireCommandToVote,
                CustomVotingCommand = normalizedCustomCmd,
                MaxChoices = draft.MaxChoices,
                AllowOptionTextVoting = draft.AllowOptionTextVoting,
                AutoCloseDurationSeconds = draft.AutoCloseDurationSeconds,
                ClosesAtUtc = null,
                PausedRemainingSeconds = null,
                WarningBeforeCloseSeconds = draft.WarningBeforeCloseSeconds,
                CloseWarningSentAtUtc = null,
                AnnounceOnAutoClose = draft.AnnounceOnAutoClose,
                ResultsVisibility = draft.ResultsVisibility,
                DisplayType = draft.DisplayType,
                ShowVoteCount = draft.ShowVoteCount,
                ShowVotePercent = draft.ShowVotePercent,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ClosedAtUtc = null,
            };

            PopulatePollOptions(entity, optionLabels);

            WorkspacePoll persisted = await store.UpsertPollAsync(entity, replaceOptions: true, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Created", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> UpdateAsync(
        Guid workspaceId,
        Guid pollId,
        PollDraft update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ValidateDraftInputs(update);

        string? normalizedCustomCmd = NormalizeCustomCommand(update.CustomVotingCommand, nameof(update));
        List<string> optionLabels = NormalizeOptionLabels(update.Options);

        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll existing = await RequirePollAsync(store, workspaceId, pollId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (existing.Status == EngagementInstanceStatus.Closed)
            {
                throw new InvalidOperationException("Cannot update a closed poll.");
            }

            if (existing.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)
            {
                if (optionLabels.Count < 2)
                {
                    throw new InvalidOperationException("An active poll must have at least two options.");
                }

                if (!update.RequireCommandToVote && (!existing.IsPrimary || update.MaxChoices != 1))
                {
                    throw new InvalidOperationException("Bare chat voting (RequireCommandToVote = false) is only permitted on the primary single-choice poll.");
                }

                if (existing.Votes.Count > 0 && optionLabels.Count < existing.Options.Count)
                {
                    throw new InvalidOperationException("Cannot remove options after votes have been cast; reset votes first.");
                }
            }

            if (normalizedCustomCmd is not null)
            {
                await this.EnsureNoCommandCollisionAsync(workspaceId, normalizedCustomCmd, pollId, cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            List<string> otherSlugs = [.. existingSlugs.Where(s => !string.Equals(s, existing.Slug, StringComparison.OrdinalIgnoreCase))];

            string slugSource = string.IsNullOrWhiteSpace(update.Slug) ? update.Title : update.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, otherSlugs, "poll");
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            existing.Title = TrimWithLimit(update.Title, MaxTitleLength);
            existing.Slug = uniqueSlug;
            existing.EligibilityRulesJson = (update.EligibilityRules ?? new EngagementEligibilityRules()).ToJson();
            existing.AllowVoteChange = update.AllowVoteChange;
            existing.RequireCommandToVote = update.RequireCommandToVote;
            existing.CustomVotingCommand = normalizedCustomCmd;
            existing.MaxChoices = update.MaxChoices;
            existing.AllowOptionTextVoting = update.AllowOptionTextVoting;
            existing.AutoCloseDurationSeconds = update.AutoCloseDurationSeconds;
            existing.WarningBeforeCloseSeconds = update.WarningBeforeCloseSeconds;
            existing.AnnounceOnAutoClose = update.AnnounceOnAutoClose;
            existing.ResultsVisibility = update.ResultsVisibility;
            existing.DisplayType = update.DisplayType;
            existing.ShowVoteCount = update.ShowVoteCount;
            existing.ShowVotePercent = update.ShowVotePercent;
            existing.UpdatedAtUtc = now;

            if (update.Options is not null)
            {
                SynchronizePollOptions(existing, optionLabels);
            }

            WorkspacePoll persisted = await store.UpsertPollAsync(existing, replaceOptions: update.Options is not null, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Updated", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> OpenAsync(
        Guid workspaceId,
        Guid pollId,
        bool? setAsPrimary = null,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll poll = await RequirePollAsync(store, workspaceId, pollId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(poll.Status, EngagementInstanceStatus.Open);

            if (poll.Options.Count < 2)
            {
                throw new InvalidOperationException("Cannot open a poll with fewer than two options.");
            }

            if (!string.IsNullOrWhiteSpace(poll.CustomVotingCommand))
            {
                await this.EnsureNoCommandCollisionAsync(workspaceId, poll.CustomVotingCommand, poll.Id, cancellationToken).ConfigureAwait(false);
            }

            bool willBePrimary;
            if (setAsPrimary == true)
            {
                willBePrimary = true;
            }
            else if (setAsPrimary == false)
            {
                willBePrimary = false;
            }
            else
            {
                WorkspacePoll? currentPrimary = await store.GetPrimaryActiveAsync(workspaceId, includeDetails: false, cancellationToken).ConfigureAwait(false);
                willBePrimary = currentPrimary is null || currentPrimary.Id == poll.Id || poll.IsPrimary;
            }

            if (!poll.RequireCommandToVote && (!willBePrimary || poll.MaxChoices != 1))
            {
                throw new InvalidOperationException(
                    "Bare chat voting (RequireCommandToVote = false) is only permitted on the primary single-choice poll.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();

            if (poll.Status == EngagementInstanceStatus.Draft)
            {
                int maxActive = await this.GetMaxActivePollsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                int currentActive = await store.CountActiveAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                if (currentActive >= maxActive)
                {
                    throw new InvalidOperationException(
                        $"Workspace has reached the maximum of {maxActive} active polls.");
                }

                if (poll.AutoCloseDurationSeconds is > 0)
                {
                    poll.ClosesAtUtc = now.AddSeconds(poll.AutoCloseDurationSeconds.Value);
                    poll.PausedRemainingSeconds = null;
                    poll.CloseWarningSentAtUtc = null;
                }
            }
            else if (poll.Status == EngagementInstanceStatus.Locked)
            {
                EngagementTimerPauseState resumed = EngagementLifecycleHelper.ResumeOnUnlock(poll.PausedRemainingSeconds, now);
                poll.ClosesAtUtc = resumed.ClosesAtUtc;
                poll.PausedRemainingSeconds = resumed.PausedRemainingSeconds;
            }

            poll.IsPrimary = willBePrimary;
            poll.Status = EngagementInstanceStatus.Open;
            poll.UpdatedAtUtc = now;

            WorkspacePoll persisted = await store.UpsertPollAsync(poll, replaceOptions: false, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Opened", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> LockAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll poll = await RequirePollAsync(store, workspaceId, pollId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(poll.Status, EngagementInstanceStatus.Locked);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            EngagementTimerPauseState pauseState = EngagementLifecycleHelper.PauseOnLock(poll.ClosesAtUtc, now);

            poll.Status = EngagementInstanceStatus.Locked;
            poll.ClosesAtUtc = pauseState.ClosesAtUtc;
            poll.PausedRemainingSeconds = pauseState.PausedRemainingSeconds;
            poll.UpdatedAtUtc = now;

            WorkspacePoll persisted = await store.UpsertPollAsync(poll, replaceOptions: false, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Locked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> UnlockAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll poll = await RequirePollAsync(store, workspaceId, pollId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (poll.Status != EngagementInstanceStatus.Locked)
            {
                throw new InvalidOperationException($"Cannot unlock poll in status {poll.Status}; poll must be Locked.");
            }

            EngagementLifecycleHelper.EnsureCanTransition(poll.Status, EngagementInstanceStatus.Open);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            EngagementTimerPauseState resumeState = EngagementLifecycleHelper.ResumeOnUnlock(poll.PausedRemainingSeconds, now);

            poll.Status = EngagementInstanceStatus.Open;
            poll.ClosesAtUtc = resumeState.ClosesAtUtc;
            poll.PausedRemainingSeconds = resumeState.PausedRemainingSeconds;
            poll.UpdatedAtUtc = now;

            WorkspacePoll persisted = await store.UpsertPollAsync(poll, replaceOptions: false, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Unlocked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> CloseAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll poll = await RequirePollAsync(store, workspaceId, pollId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(poll.Status, EngagementInstanceStatus.Closed);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            poll.Status = EngagementInstanceStatus.Closed;
            poll.IsPrimary = false;
            poll.ClosesAtUtc = null;
            poll.PausedRemainingSeconds = null;
            poll.ClosedAtUtc = now;
            poll.UpdatedAtUtc = now;

            WorkspacePoll persisted = await store.UpsertPollAsync(poll, replaceOptions: false, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Closed", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> SetPrimaryAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll poll = await RequirePollAsync(store, workspaceId, pollId, includeDetails: false, cancellationToken).ConfigureAwait(false);
            if (poll.Status is not (EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                throw new InvalidOperationException("Only Open or Locked polls can be promoted to primary.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspacePoll updated = await store.SetPrimaryAsync(workspaceId, pollId, now, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Poll '{pollId}' was not found.");

            await this.PublishEventAsync(updated, "PrimaryChanged", now, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspacePoll> ResetVotesAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspacePoll updated = await store.ResetVotesAsync(workspaceId, pollId, now, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Poll '{pollId}' was not found in workspace '{workspaceId}'.");

            await this.PublishEventAsync(updated, "VotesReset", now, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll? existing = await store.GetByIdAsync(workspaceId, pollId, includeDetails: false, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return false;
            }

            bool deleted = await store.DeletePollAsync(workspaceId, pollId, cancellationToken).ConfigureAwait(false);
            if (deleted)
            {
                DateTimeOffset now = this._timeProvider.GetUtcNow();
                existing.Votes.Clear();
                await this.PublishEventAsync(existing, "Deleted", now, cancellationToken).ConfigureAwait(false);
            }

            return deleted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<PollDraft> BuildCloneDraftAsync(
        Guid workspaceId,
        Guid sourcePollId,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        WorkspacePoll source = await RequirePollAsync(store, workspaceId, sourcePollId, includeDetails: true, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> existingSlugs = await store.GetExistingSlugsAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        string cloneTitle = EngagementSlugHelper.BuildCloneTitle(source.Title, "Poll");
        string cloneSlug = EngagementSlugHelper.BuildCloneSlug(source.Slug, existingSlugs, "poll");
        EngagementEligibilityRules copiedRules = EngagementEligibilityRules.FromJsonOrDefault(source.EligibilityRulesJson);
        List<string> copiedOptions = [.. source.Options.OrderBy(static o => o.OptionNumber).Select(static o => o.Label)];

        return new PollDraft(
            WorkspaceId: workspaceId,
            Title: cloneTitle,
            Slug: cloneSlug,
            IsPrimary: false,
            Status: EngagementInstanceStatus.Draft,
            EligibilityRules: copiedRules,
            AllowVoteChange: source.AllowVoteChange,
            RequireCommandToVote: source.RequireCommandToVote,
            CustomVotingCommand: source.CustomVotingCommand,
            MaxChoices: source.MaxChoices,
            AllowOptionTextVoting: source.AllowOptionTextVoting,
            AutoCloseDurationSeconds: source.AutoCloseDurationSeconds,
            WarningBeforeCloseSeconds: source.WarningBeforeCloseSeconds,
            AnnounceOnAutoClose: source.AnnounceOnAutoClose,
            ResultsVisibility: source.ResultsVisibility,
            DisplayType: source.DisplayType,
            ShowVoteCount: source.ShowVoteCount,
            ShowVotePercent: source.ShowVotePercent,
            ClosesAtUtc: null,
            PausedRemainingSeconds: null,
            CloseWarningSentAtUtc: null,
            Options: copiedOptions);
    }

    /// <inheritdoc/>
    public async ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(
        PollVoteByOptionIdsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.OptionIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformUserId);

        return await this.CastVoteCoreAsync(
            request.WorkspaceId,
            request.PollId,
            request.PlatformId,
            request.PlatformUserId,
            request.DisplayName,
            request.IsNonChatChannel,
            request.ViewerProfileId,
            request.Designations,
            request.SubscriptionTier,
            request.DiscordRoleIds,
            poll => ResolveOptionsByIds(poll, request.OptionIds),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<PollVoteResult> CastVoteFromInputAsync(
        PollVoteFromInputRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformUserId);

        return await this.CastVoteCoreAsync(
            request.WorkspaceId,
            request.PollId,
            request.PlatformId,
            request.PlatformUserId,
            request.DisplayName,
            request.IsNonChatChannel,
            request.ViewerProfileId,
            request.Designations,
            request.SubscriptionTier,
            request.DiscordRoleIds,
            poll => ResolveOptionsFromInput(poll, request.Input, request.IsBareChatMessage),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<PollResultsSnapshot?> GetPollResultsAsync(
        Guid workspaceId,
        Guid pollId,
        bool includeHiddenResults = false,
        Guid? viewerProfileId = null,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        IPollStore store = this.RequireStore();
        WorkspacePoll? poll = await store
            .GetByIdAsync(workspaceId, pollId, includeDetails: true, cancellationToken)
            .ConfigureAwait(false);

        if (poll is null)
        {
            return null;
        }

        Guid? resolvedProfileId = viewerProfileId is Guid explicitId && explicitId != Guid.Empty
            ? explicitId
            : null;
        string normalizedPlatform = string.IsNullOrWhiteSpace(platformId)
            ? string.Empty
            : platformId.Trim().ToLowerInvariant();
        string normalizedUserId = string.IsNullOrWhiteSpace(platformUserId)
            ? string.Empty
            : platformUserId.Trim().ToLowerInvariant();

        if (!resolvedProfileId.HasValue
            && !string.IsNullOrEmpty(normalizedPlatform)
            && !string.IsNullOrEmpty(normalizedUserId))
        {
            resolvedProfileId = await this.ResolveCanonicalProfileIdAsync(
                workspaceId,
                normalizedPlatform,
                normalizedUserId,
                cancellationToken).ConfigureAwait(false);
        }

        List<Guid> viewerVotedOptionIds = [];
        if (resolvedProfileId.HasValue || (!string.IsNullOrEmpty(normalizedPlatform) && !string.IsNullOrEmpty(normalizedUserId)))
        {
            viewerVotedOptionIds = [.. poll.Votes
                .Where(v =>
                    (resolvedProfileId.HasValue && v.ViewerProfileId == resolvedProfileId.Value)
                    || (!string.IsNullOrEmpty(normalizedPlatform)
                        && !string.IsNullOrEmpty(normalizedUserId)
                        && string.Equals(v.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(v.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)))
                .Select(static v => v.OptionId)
                .Distinct()];
        }

        bool viewerHasVoted = viewerVotedOptionIds.Count > 0;
        bool resultsVisible = includeHiddenResults || IsResultsVisibleToViewer(poll, viewerHasVoted);

        return BuildResultsSnapshot(poll, resultsVisible, viewerHasVoted, viewerVotedOptionIds);
    }

    /// <summary>
    /// Shared vote execution pipeline handling locking, eligibility, cross-platform deduplication,
    /// <see cref="WorkspacePoll.AllowVoteChange"/> replacement, atomic persistence, and <see cref="PollUpdatedEvent"/> publishing.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private async ValueTask<PollVoteResult> CastVoteCoreAsync(
        Guid workspaceId,
        Guid pollId,
        string platformId,
        string platformUserId,
        string displayName,
        bool isNonChatChannel,
        Guid? explicitViewerProfileId,
        PlatformUserDesignations designations,
        int? subscriptionTier,
        IReadOnlyCollection<string>? discordRoleIds,
        Func<WorkspacePoll, (List<WorkspacePollOption> Selected, string? FailureReason)> optionResolver,
        CancellationToken cancellationToken)
    {
        IPollStore store = this.RequireStore();
        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspacePoll? poll = await store
                .GetByIdAsync(workspaceId, pollId, includeDetails: true, cancellationToken)
                .ConfigureAwait(false);

            if (poll is null)
            {
                return new PollVoteResult(Succeeded: false, FailureReason: "poll_not_found");
            }

            if (poll.Status != EngagementInstanceStatus.Open)
            {
                return new PollVoteResult(Succeeded: false, FailureReason: "poll_not_open", Poll: poll);
            }

            (List<WorkspacePollOption> selectedOptions, string? resolutionFailure) = optionResolver(poll);
            if (resolutionFailure is not null || selectedOptions.Count == 0)
            {
                return new PollVoteResult(
                    Succeeded: false,
                    FailureReason: resolutionFailure ?? "invalid_vote_option",
                    Poll: poll);
            }

            EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(poll.EligibilityRulesJson);
            Guid? canonicalProfileId = explicitViewerProfileId is Guid explicitId && explicitId != Guid.Empty
                ? explicitId
                : null;

            if (this._eligibilityEvaluator is not null)
            {
                EngagementEligibilityResult eligibility = await this._eligibilityEvaluator.EvaluateAsync(
                    new EngagementEligibilityRequest(
                        WorkspaceId: workspaceId,
                        PlatformId: normalizedPlatform,
                        PlatformUserId: normalizedUserId,
                        Rules: rules,
                        IsNonChatChannel: isNonChatChannel,
                        ViewerProfileId: canonicalProfileId,
                        EntryCostPoints: null,
                        Designations: designations,
                        SubscriptionTier: subscriptionTier,
                        DiscordRoleIds: discordRoleIds),
                    cancellationToken).ConfigureAwait(false);

                if (eligibility.CanonicalProfileId is Guid resolvedId && resolvedId != Guid.Empty)
                {
                    canonicalProfileId = resolvedId;
                }

                if (!eligibility.IsEligible)
                {
                    return new PollVoteResult(
                        Succeeded: false,
                        FailureReason: eligibility.FailureReason ?? "eligibility_not_met",
                        Poll: poll);
                }
            }
            else if (!canonicalProfileId.HasValue)
            {
                canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(
                    workspaceId,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false);
            }

            Guid voterProfileKey = canonicalProfileId ?? BuildDeterministicVoterId(workspaceId, normalizedPlatform, normalizedUserId);

            List<WorkspacePollVote> existingVotes = [.. poll.Votes.Where(v =>
                v.ViewerProfileId == voterProfileKey
                || (canonicalProfileId.HasValue && v.ViewerProfileId == canonicalProfileId.Value)
                || (string.Equals(v.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)))];

            bool replacedPrevious = existingVotes.Count > 0;
            if (replacedPrevious && !poll.AllowVoteChange)
            {
                return new PollVoteResult(Succeeded: false, FailureReason: "already_voted", Poll: poll);
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            DateTimeOffset initialVotedAt = existingVotes.Count > 0
                ? existingVotes.Min(static v => v.VotedAtUtc)
                : now;
            string safeDisplayName = TrimWithLimit(
                string.IsNullOrWhiteSpace(displayName) ? normalizedUserId : displayName,
                128);

            List<WorkspacePollVote> newVotes = new(selectedOptions.Count);
            foreach (WorkspacePollOption option in selectedOptions)
            {
                newVotes.Add(new WorkspacePollVote
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PollId = poll.Id,
                    OptionId = option.Id,
                    ViewerProfileId = voterProfileKey,
                    PlatformId = normalizedPlatform,
                    PlatformUserId = normalizedUserId,
                    DisplayName = safeDisplayName,
                    VotedAtUtc = initialVotedAt,
                    UpdatedAtUtc = now,
                });
            }

            await store.ReplaceViewerVotesAsync(
                poll.Id,
                voterProfileKey,
                normalizedPlatform,
                normalizedUserId,
                newVotes,
                cancellationToken).ConfigureAwait(false);

            WorkspacePoll updatedPoll = await store
                .GetByIdAsync(workspaceId, poll.Id, includeDetails: true, cancellationToken)
                .ConfigureAwait(false) ?? poll;

            await this.PublishEventAsync(updatedPoll, "Voted", now, cancellationToken).ConfigureAwait(false);
            return new PollVoteResult(
                Succeeded: true,
                Poll: updatedPoll,
                SelectedOptions: selectedOptions.AsReadOnly(),
                ReplacedPreviousVote: replacedPrevious);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Resolves and deduplicates explicit option IDs against <paramref name="poll"/> and enforces <see cref="WorkspacePoll.MaxChoices"/>.
    /// </summary>
    private static (List<WorkspacePollOption> Selected, string? FailureReason) ResolveOptionsByIds(
        WorkspacePoll poll,
        IReadOnlyList<Guid> optionIds)
    {
        Dictionary<Guid, WorkspacePollOption> byId = poll.Options.ToDictionary(static o => o.Id);
        List<WorkspacePollOption> selected = [];
        HashSet<Guid> seen = [];

        foreach (Guid optionId in optionIds)
        {
            if (optionId == Guid.Empty)
            {
                continue;
            }

            if (!byId.TryGetValue(optionId, out WorkspacePollOption? option))
            {
                return ([], "invalid_vote_option");
            }

            if (seen.Add(option.Id))
            {
                selected.Add(option);
            }
        }

        return selected.Count == 0
            ? ([], "no_options_selected")
            : selected.Count > poll.MaxChoices
            ? ([], "too_many_choices")
            : (selected, null);
    }

    /// <summary>
    /// Resolves chat or command vote text against <paramref name="poll"/> options, enforcing bare-chat rules,
    /// multi-choice space/comma splitting and deduplication before <see cref="WorkspacePoll.MaxChoices"/>,
    /// and strict priority of valid option numbers over option text.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Option labels are matched against lowercase invariant normalized labels.")]
    internal static (List<WorkspacePollOption> Selected, string? FailureReason) ResolveOptionsFromInput(
        WorkspacePoll poll,
        string? rawInput,
        bool isBareChatMessage)
    {
        if (isBareChatMessage)
        {
            if (poll.MaxChoices > 1)
            {
                return ([], "bare_chat_multi_choice_not_allowed");
            }

            if (poll.RequireCommandToVote)
            {
                return ([], "command_required");
            }

            if (!poll.IsPrimary)
            {
                return ([], "not_primary_poll");
            }
        }

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return ([], "invalid_vote_option");
        }

        string trimmed = rawInput.Trim();
        if (isBareChatMessage && trimmed.StartsWith('!'))
        {
            return ([], "invalid_bare_vote");
        }

        Dictionary<int, WorkspacePollOption> byNumber = poll.Options.ToDictionary(static o => o.OptionNumber);
        Dictionary<string, WorkspacePollOption> byLabel = BuildLabelLookup(poll.Options);

        if (poll.MaxChoices <= 1)
        {
            WorkspacePollOption? match = MatchSingleToken(trimmed, byNumber, byLabel, poll.AllowOptionTextVoting);
            return match is null
                ? ([], "invalid_vote_option")
                : ([match], null);
        }

        // Multi-choice (MaxChoices > 1): split on spaces and commas, deduplicate BEFORE checking MaxChoices,
        // and disable option-text matching when input contains whitespace.
        bool hasWhitespace = trimmed.Any(char.IsWhiteSpace);
        bool allowTextMatching = poll.AllowOptionTextVoting && !hasWhitespace;
        string[] tokens = trimmed.Split(_multiChoiceSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (tokens.Length == 0)
        {
            return ([], "invalid_vote_option");
        }

        List<WorkspacePollOption> selected = [];
        HashSet<Guid> seenOptionIds = [];

        foreach (string token in tokens)
        {
            WorkspacePollOption? matched = MatchSingleToken(token, byNumber, byLabel, allowTextMatching);
            if (matched is null)
            {
                return ([], "invalid_vote_option");
            }

            if (seenOptionIds.Add(matched.Id))
            {
                selected.Add(matched);
            }
        }

        return selected.Count > poll.MaxChoices
            ? ([], "too_many_choices")
            : (selected, null);
    }

    /// <summary>
    /// Matches a single trimmed token against option numbers strictly first, then normalized option label text when permitted.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Option labels are matched against lowercase invariant normalized labels.")]
    private static WorkspacePollOption? MatchSingleToken(
        string token,
        Dictionary<int, WorkspacePollOption> byNumber,
        Dictionary<string, WorkspacePollOption> byLabel,
        bool allowOptionTextVoting)
    {
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int optionNumber)
            && byNumber.TryGetValue(optionNumber, out WorkspacePollOption? numericOption))
        {
            return numericOption;
        }

        if (allowOptionTextVoting)
        {
            string normalized = token.Trim().ToLowerInvariant();
            if (byLabel.TryGetValue(normalized, out WorkspacePollOption? textOption))
            {
                return textOption;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds a normalized label lookup preserving the lowest <see cref="WorkspacePollOption.OptionNumber"/> on duplicates.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Option labels are normalized to lowercase invariant.")]
    private static Dictionary<string, WorkspacePollOption> BuildLabelLookup(IEnumerable<WorkspacePollOption> options)
    {
        Dictionary<string, WorkspacePollOption> lookup = new(StringComparer.OrdinalIgnoreCase);
        foreach (WorkspacePollOption option in options.OrderBy(static o => o.OptionNumber))
        {
            string key = string.IsNullOrWhiteSpace(option.NormalizedLabel)
                ? option.Label.Trim().ToLowerInvariant()
                : option.NormalizedLabel;

            if (!string.IsNullOrEmpty(key))
            {
                _ = lookup.TryAdd(key, option);
            }
        }

        return lookup;
    }

    /// <summary>
    /// Determines whether poll tallies should be revealed to a viewer under <see cref="WorkspacePoll.ResultsVisibility"/>.
    /// </summary>
    private static bool IsResultsVisibleToViewer(WorkspacePoll poll, bool viewerHasVoted) =>
        poll.ResultsVisibility switch
        {
            PollResultsVisibility.Live => true,
            PollResultsVisibility.AfterVoting => viewerHasVoted || poll.Status == EngagementInstanceStatus.Closed,
            PollResultsVisibility.AfterClose => poll.Status == EngagementInstanceStatus.Closed,
            _ => true,
        };

    /// <summary>
    /// Computes per-option counts, percentages, and totals for <paramref name="poll"/>.
    /// </summary>
    internal static PollResultsSnapshot BuildResultsSnapshot(
        WorkspacePoll poll,
        bool resultsVisible,
        bool viewerHasVoted,
        IReadOnlyList<Guid> viewerVotedOptionIds)
    {
        Dictionary<Guid, int> countsByOptionId = [];
        foreach (WorkspacePollVote vote in poll.Votes)
        {
            countsByOptionId[vote.OptionId] = countsByOptionId.TryGetValue(vote.OptionId, out int count)
                ? count + 1
                : 1;
        }

        int rawTotalVotes = poll.Votes.Count;
        int rawTotalVoters = poll.Votes.Select(static v => v.ViewerProfileId).Distinct().Count();

        List<PollOptionResult> optionResults = [];
        foreach (WorkspacePollOption option in poll.Options.OrderBy(static o => o.OptionNumber))
        {
            if (!resultsVisible)
            {
                optionResults.Add(new PollOptionResult(option.Id, option.OptionNumber, option.Label, 0, 0.0));
                continue;
            }

            int voteCount = countsByOptionId.TryGetValue(option.Id, out int c) ? c : 0;
            double percent = rawTotalVotes > 0
                ? Math.Round(voteCount * 100.0 / rawTotalVotes, 1, MidpointRounding.AwayFromZero)
                : 0.0;

            optionResults.Add(new PollOptionResult(option.Id, option.OptionNumber, option.Label, voteCount, percent));
        }

        return new PollResultsSnapshot(
            PollId: poll.Id,
            WorkspaceId: poll.WorkspaceId,
            Title: poll.Title,
            Slug: poll.Slug,
            Status: poll.Status,
            ResultsVisibility: poll.ResultsVisibility,
            DisplayType: poll.DisplayType,
            ShowVoteCount: poll.ShowVoteCount,
            ShowVotePercent: poll.ShowVotePercent,
            ResultsVisible: resultsVisible,
            ViewerHasVoted: viewerHasVoted,
            TotalVotes: resultsVisible ? rawTotalVotes : 0,
            TotalVoters: resultsVisible ? rawTotalVoters : 0,
            Options: optionResults.AsReadOnly(),
            ViewerVotedOptionIds: viewerVotedOptionIds);
    }

    /// <summary>
    /// Validates a candidate custom voting command against <see cref="IWorkspaceCommandCollisionChecker"/>.
    /// </summary>
    private async ValueTask EnsureNoCommandCollisionAsync(
        Guid workspaceId,
        string customCommand,
        Guid? excludePollId,
        CancellationToken cancellationToken)
    {
        if (this._collisionChecker is null)
        {
            return;
        }

        CommandCollisionResult collision = await this._collisionChecker
            .CheckCollisionAsync(workspaceId, customCommand, excludePollId, cancellationToken)
            .ConfigureAwait(false);

        if (collision.HasCollision)
        {
            throw new InvalidOperationException(
                collision.Message ?? $"Custom voting command '!{collision.NormalizedTrigger}' collides with an existing command.");
        }
    }

    /// <summary>
    /// Resolves the canonical viewer profile identifier for <paramref name="platformId"/> and <paramref name="platformUserId"/> when available.
    /// </summary>
    private async ValueTask<Guid?> ResolveCanonicalProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken)
    {
        if (this._identityService is not null)
        {
            Guid? id = await this._identityService
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false);
            if (id.HasValue)
            {
                return id;
            }
        }

        return this._profileStore is not null
            ? await this._profileStore
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Resolves the configured <see cref="WorkspaceEngagementSettings.MaxActivePolls"/> limit for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<int> GetMaxActivePollsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._engagementSettingsStore is null)
        {
            return new WorkspaceEngagementSettings { WorkspaceId = workspaceId }.MaxActivePolls;
        }

        WorkspaceEngagementSettings settings = await this._engagementSettingsStore
            .GetOrDefaultAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return settings.MaxActivePolls;
    }

    /// <summary>
    /// Publishes a <see cref="PollUpdatedEvent"/> on <see cref="IEventBus"/> when configured.
    /// </summary>
    private ValueTask PublishEventAsync(
        WorkspacePoll poll,
        string eventType,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null)
        {
            return ValueTask.CompletedTask;
        }

        PollResultsSnapshot snapshot = BuildResultsSnapshot(
            poll,
            resultsVisible: true,
            viewerHasVoted: false,
            viewerVotedOptionIds: []);

        return this._eventBus.PublishAsync(
            new PollUpdatedEvent(
                poll.WorkspaceId,
                poll.Id,
                eventType,
                poll.Status,
                poll.ResultsVisibility,
                poll.DisplayType,
                poll.ShowVoteCount,
                poll.ShowVotePercent,
                snapshot.TotalVotes,
                snapshot.TotalVoters,
                snapshot.Options,
                occurredAtUtc),
            cancellationToken);
    }

    /// <summary>
    /// Loads a poll by identifier or throws <see cref="InvalidOperationException"/> when missing.
    /// </summary>
    private static async ValueTask<WorkspacePoll> RequirePollAsync(
        IPollStore store,
        Guid workspaceId,
        Guid pollId,
        bool includeDetails,
        CancellationToken cancellationToken) =>
        await store.GetByIdAsync(workspaceId, pollId, includeDetails, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Poll '{pollId}' was not found in workspace '{workspaceId}'.");

    /// <summary>
    /// Validates incoming draft configuration values.
    /// </summary>
    private static void ValidateDraftInputs(PollDraft draft)
    {
        if (draft.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(draft));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Title);
        ArgumentOutOfRangeException.ThrowIfLessThan(draft.MaxChoices, 1);

        if (draft.AutoCloseDurationSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(draft.AutoCloseDurationSeconds.Value, 0);
        }

        if (draft.WarningBeforeCloseSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(draft.WarningBeforeCloseSeconds.Value);
        }
    }

    /// <summary>
    /// Normalizes an optional custom voting command trigger to lowercase without leading <c>!</c>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes command triggers to lowercase invariant.")]
    internal static string? NormalizeCustomCommand(string? rawCommand, string paramName = "customCommand")
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
        {
            return null;
        }

        string trimmed = rawCommand.Trim().TrimStart('!').Trim();
        return string.IsNullOrEmpty(trimmed)
            ? null
            : trimmed.Any(char.IsWhiteSpace)
            ? throw new ArgumentException("Custom voting command cannot contain whitespace.", paramName)
            : trimmed.Length > MaxCustomCommandLength
            ? throw new ArgumentOutOfRangeException(
                paramName,
                rawCommand,
                $"Custom voting command cannot exceed {MaxCustomCommandLength} characters.")
            : trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Trims and normalizes option labels from an optional input list.
    /// </summary>
    private static List<string> NormalizeOptionLabels(IReadOnlyList<string>? rawOptions)
    {
        if (rawOptions is null)
        {
            return [];
        }

        List<string> labels = new(rawOptions.Count);
        foreach (string raw in rawOptions)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                labels.Add(TrimWithLimit(raw, MaxOptionLabelLength));
            }
        }

        return labels;
    }

    /// <summary>
    /// Populates 1-based <see cref="WorkspacePollOption"/> entities on a newly created poll.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Option labels are normalized to lowercase invariant.")]
    private static void PopulatePollOptions(WorkspacePoll poll, List<string> labels)
    {
        for (int i = 0; i < labels.Count; i++)
        {
            string label = labels[i];
            poll.Options.Add(new WorkspacePollOption
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = poll.WorkspaceId,
                PollId = poll.Id,
                OptionNumber = i + 1,
                Label = label,
                NormalizedLabel = label.ToLowerInvariant(),
            });
        }
    }

    /// <summary>
    /// Synchronizes <see cref="WorkspacePoll.Options"/> on an existing poll while preserving option IDs for matching <see cref="WorkspacePollOption.OptionNumber"/> values.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Option labels are normalized to lowercase invariant.")]
    private static void SynchronizePollOptions(WorkspacePoll poll, List<string> labels)
    {
        Dictionary<int, WorkspacePollOption> existingByNumber = poll.Options.ToDictionary(static o => o.OptionNumber);
        poll.Options.Clear();

        for (int i = 0; i < labels.Count; i++)
        {
            int optionNumber = i + 1;
            string label = labels[i];
            if (existingByNumber.TryGetValue(optionNumber, out WorkspacePollOption? existingOption))
            {
                existingOption.Label = label;
                existingOption.NormalizedLabel = label.ToLowerInvariant();
                poll.Options.Add(existingOption);
            }
            else
            {
                poll.Options.Add(new WorkspacePollOption
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = poll.WorkspaceId,
                    PollId = poll.Id,
                    OptionNumber = optionNumber,
                    Label = label,
                    NormalizedLabel = label.ToLowerInvariant(),
                });
            }
        }
    }

    /// <summary>
    /// Derives a deterministic non-empty per-viewer <see cref="Guid"/> when no persisted canonical viewer profile exists.
    /// </summary>
    private static Guid BuildDeterministicVoterId(
        Guid workspaceId,
        string normalizedPlatform,
        string normalizedUserId)
    {
        string input = $"poll-voter:{workspaceId:N}:{normalizedPlatform}:{normalizedUserId}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// Trims a string and enforces a maximum character length.
    /// </summary>
    private static string TrimWithLimit(string value, int maxLength)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    /// <summary>
    /// Gets or creates the workspace-scoped semaphore serializing poll mutations.
    /// </summary>
    private SemaphoreSlim GetWorkspaceLock(Guid workspaceId) =>
        this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Returns the configured <see cref="IPollStore"/> or throws <see cref="InvalidOperationException"/> when unconfigured.
    /// </summary>
    private IPollStore RequireStore() =>
        this._pollStore ?? throw new InvalidOperationException("IPollStore is required for poll operations.");
}
