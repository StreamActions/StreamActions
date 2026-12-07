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

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Loyalty;

/// <summary>
/// Unit tests for <see cref="ActiveEngagementGuard"/> and <see cref="ViewerIdentityService"/>.
/// </summary>
public sealed class ViewerIdentityServiceTests
{
    #region ActiveEngagementGuard

    [Fact]
    [Trait("Member", "ActiveEngagementGuard")]
    public async Task EvaluateAsyncWhenNoContributorsRegisteredReturnsUnblocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ActiveEngagementGuard guard = new();

        ActiveEngagementCheckResult result = await guard.EvaluateAsync(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "twitch",
            "1001",
            ct);

        _ = result.IsBlocked.Should().BeFalse();
        _ = result.BlockingReason.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "ActiveEngagementGuard")]
    public async Task EvaluateAsyncWhenContributorBlocksShortCircuitsAndReturnsBlockingResult()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubEngagementContributor first = new(new ActiveEngagementCheckResult(false));
        StubEngagementContributor second = new(new ActiveEngagementCheckResult(true, "Viewer is entered in an active giveaway.", "Giveaway"));
        StubEngagementContributor third = new(new ActiveEngagementCheckResult(true, "Should not be reached.", "Other"));

        ActiveEngagementGuard guard = new([first, second, third]);
        ActiveEngagementCheckResult result = await guard.EvaluateAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), "twitch", "1001", ct);

        _ = result.IsBlocked.Should().BeTrue();
        _ = result.BlockingReason.Should().Be("Viewer is entered in an active giveaway.");
        _ = result.BlockingFeature.Should().Be("Giveaway");
        _ = first.CallCount.Should().Be(1);
        _ = second.CallCount.Should().Be(1);
        _ = third.CallCount.Should().Be(0);
    }

    #endregion

    #region ConnectIdentityAsync

    [Fact]
    [Trait("Member", "ConnectIdentityAsync")]
    public async Task ConnectIdentityAsyncWhenNewIdentityLinksAsSecondaryAndRecordsAuditLog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid actorUserId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        InMemoryIdentityStore store = new(timeProvider);
        InMemorySettingsStore settingsStore = new();
        InMemoryAuditLogService auditLogService = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        ViewerProfileService profileService = new(store, settingsStore, eventBus: eventBus, timeProvider: timeProvider);

        ViewerLoyaltyProfile primary = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "tw-1", "alice", "Alice", ct);
        await profileService.ObserveIdentityAsync(workspaceId, "twitch", "tw-1", "alice_renamed", "AliceRenamed", ct);

        ViewerIdentityService service = new(
            store,
            settingsStore,
            new ActiveEngagementGuard(),
            profileService,
            auditLogService,
            eventBus,
            timeProvider);

        ViewerIdentityLinkResult result = await service.ConnectIdentityAsync(
            workspaceId,
            primary.Id,
            "DISCORD",
            "DC-1",
            "Alice_DC",
            "AliceDC",
            actorUserId,
            "Broadcaster",
            AuditSource.WebUI,
            ct);

        _ = result.Succeeded.Should().BeTrue();
        _ = result.CanonicalProfileId.Should().Be(primary.Id);
        _ = result.RemovedOrphanedProfile.Should().BeFalse();
        _ = result.Identity.Should().NotBeNull();
        _ = result.Identity!.PlatformId.Should().Be("discord");
        _ = result.Identity.PlatformUserId.Should().Be("dc-1");
        _ = result.Identity.NormalizedLogin.Should().Be("alice_dc");
        _ = result.Identity.IsPrimary.Should().BeFalse();
        _ = result.Identity.LinkedAtUtc.Should().Be(t0);

        // Cache was flushed before link
        ViewerLoyaltyProfile? flushedPrimary = await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct);
        _ = flushedPrimary!.LastKnownLogin.Should().Be("alice_renamed");

        _ = auditLogService.Entries.Should().ContainSingle();
        _ = auditLogService.Entries[0].ActionType.Should().Be("ViewerIdentityConnected");
        _ = auditLogService.Entries[0].ActorUserId.Should().Be(actorUserId);
        _ = auditLogService.Entries[0].Source.Should().Be(AuditSource.WebUI);
    }

    [Fact]
    [Trait("Member", "ConnectIdentityAsync")]
    public async Task ConnectIdentityAsyncWhenStandaloneProfileExistsReparentsAndRemovesOrphanWithoutDuplicatingBalances()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        InMemoryIdentityStore store = new(timeProvider);
        InMemorySettingsStore settingsStore = new();
        InMemoryAuditLogService auditLogService = new();

        ViewerLoyaltyProfile primary = await store.SetPointsAsync(workspaceId, "twitch", "tw-1", 500, ct);
        ViewerLoyaltyProfile standalone = await store.SetPointsAsync(workspaceId, "discord", "dc-1", 125, ct);

        ViewerIdentityService service = new(store, settingsStore, auditLogService: auditLogService, timeProvider: timeProvider);

        ViewerIdentityLinkResult result = await service.ConnectIdentityAsync(
            workspaceId,
            primary.Id,
            "discord",
            "dc-1",
            "alice_dc",
            "AliceDC",
            cancellationToken: ct);

        _ = result.Succeeded.Should().BeTrue();
        _ = result.RemovedOrphanedProfile.Should().BeTrue();
        _ = (await store.GetCanonicalProfileAsync(workspaceId, standalone.Id, ct)).Should().BeNull();
        _ = (await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.Points.Should().Be(500L);
        _ = (await store.GetProfileAsync(workspaceId, "discord", "dc-1", ct))!.Points.Should().Be(500L);
        _ = (await service.ResolveProfileIdAsync(workspaceId, "discord", "dc-1", ct)).Should().Be(primary.Id);
    }

    [Fact]
    [Trait("Member", "ConnectIdentityAsync")]
    public async Task ConnectIdentityAsyncWhenAlreadyLinkedToMultiIdentityProfileOrBlockedByEngagementRejects()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        InMemoryIdentityStore store = new(timeProvider);
        InMemorySettingsStore settingsStore = new();

        ViewerLoyaltyProfile profileA = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "tw-a", "a", "A", ct);
        ViewerLoyaltyProfile profileB = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "tw-b", "b", "B", ct);
        _ = await store.ConnectIdentityAsync(workspaceId, profileB.Id, "discord", "dc-b", "b_dc", "BDC", t0, ct);

        ViewerIdentityService service = new(store, settingsStore, timeProvider: timeProvider);
        ViewerIdentityLinkResult multiResult = await service.ConnectIdentityAsync(workspaceId, profileA.Id, "discord", "dc-b", cancellationToken: ct);
        _ = multiResult.Succeeded.Should().BeFalse();

        ActiveEngagementGuard blockingGuard = new([new StubEngagementContributor(new ActiveEngagementCheckResult(true, "Active giveaway", "Giveaway"))]);
        ViewerIdentityService guardedService = new(store, settingsStore, blockingGuard, timeProvider: timeProvider);
        ViewerIdentityLinkResult guardedResult = await guardedService.ConnectIdentityAsync(workspaceId, profileA.Id, "youtube", "yt-a", cancellationToken: ct);
        _ = guardedResult.Succeeded.Should().BeFalse();
        _ = guardedResult.FailureReason.Should().Contain("Active giveaway");
    }

    #endregion

    #region DisconnectIdentityAsync

    [Fact]
    [Trait("Member", "DisconnectIdentityAsync")]
    public async Task DisconnectIdentityAsyncEnforcesLastIdentityEngagementAndCooldownGuardsAndPromotesReplacement()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        InMemoryIdentityStore store = new(timeProvider);
        InMemorySettingsStore settingsStore = new();
        InMemoryAuditLogService auditLogService = new();
        _ = await settingsStore.UpsertAsync(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            ViewerIdentityLinkCooldownHours = 24,
        }, ct);

        ViewerLoyaltyProfile profile = await store.SetPointsAsync(workspaceId, "twitch", "tw-1", 400, ct);
        _ = await store.RecordFollowAsync(workspaceId, "twitch", "tw-1", "alice", "Alice", t0, ct);
        await store.AddWatchTimeAndXpAsync(workspaceId, "twitch", "tw-1", 600, 150, ct);

        StubEngagementContributor engagement = new(new ActiveEngagementCheckResult(false));
        ViewerIdentityService service = new(
            store,
            settingsStore,
            new ActiveEngagementGuard([engagement]),
            auditLogService: auditLogService,
            timeProvider: timeProvider);

        // Last-Identity Guard rejects disconnecting sole identity
        ViewerIdentityUnlinkResult lastGuard = await service.DisconnectIdentityAsync(workspaceId, profile.Id, "twitch", "tw-1", cancellationToken: ct);
        _ = lastGuard.Succeeded.Should().BeFalse();

        // Connect secondary identity
        _ = (await service.ConnectIdentityAsync(workspaceId, profile.Id, "discord", "dc-1", "alice_dc", "AliceDC", cancellationToken: ct)).Succeeded.Should().BeTrue();

        // Within 24h cooldown -> rejected
        timeProvider.Advance(TimeSpan.FromHours(12));
        _ = (await service.DisconnectIdentityAsync(workspaceId, profile.Id, "discord", "dc-1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        // Advance past 24h cooldown, but engagement is active -> rejected
        timeProvider.Advance(TimeSpan.FromHours(13));
        engagement.NextResult = new ActiveEngagementCheckResult(true, "Pending store redemption", "LoyaltyStore");
        ViewerIdentityUnlinkResult engagementBlocked = await service.DisconnectIdentityAsync(workspaceId, profile.Id, "twitch", "tw-1", cancellationToken: ct);
        _ = engagementBlocked.Succeeded.Should().BeFalse();
        _ = engagementBlocked.FailureReason.Should().Contain("Pending store redemption");

        // Clear engagement and disconnect primary twitch:tw-1 -> promotes discord:dc-1, retains balances on canonical, moves twitch:tw-1 to fresh 0-balance profile
        engagement.NextResult = new ActiveEngagementCheckResult(false);
        ViewerIdentityUnlinkResult disconnected = await service.DisconnectIdentityAsync(
            workspaceId,
            profile.Id,
            "twitch",
            "tw-1",
            Guid.CreateVersion7(),
            "Viewer",
            AuditSource.WebUI,
            ct);

        _ = disconnected.Succeeded.Should().BeTrue();
        _ = disconnected.CanonicalProfileId.Should().Be(profile.Id);
        _ = disconnected.FreshProfileId.Should().NotBeNull();
        _ = disconnected.FreshProfileId.Should().NotBe(profile.Id);
        _ = disconnected.PromotedPrimaryIdentity.Should().NotBeNull();
        _ = disconnected.PromotedPrimaryIdentity!.PlatformId.Should().Be("discord");
        _ = disconnected.PromotedPrimaryIdentity.IsPrimary.Should().BeTrue();

        // Disconnected identity now sits on fresh 0-balance profile with IsPrimary = true and LastUnlinkedAtUtc = now
        ViewerLoyaltyProfile? unlinkedTwitch = await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct);
        _ = unlinkedTwitch.Should().NotBeNull();
        _ = unlinkedTwitch!.Id.Should().Be(disconnected.FreshProfileId!.Value);
        _ = unlinkedTwitch.Points.Should().Be(0L);
        _ = unlinkedTwitch.WatchTimeSeconds.Should().Be(0L);
        _ = unlinkedTwitch.ChatXp.Should().Be(0L);
        _ = unlinkedTwitch.HasEverFollowed.Should().BeFalse();

        // Canonical profile retained all balances and history on discord:dc-1
        ViewerLoyaltyProfile? canonicalRemaining = await store.GetProfileAsync(workspaceId, "discord", "dc-1", ct);
        _ = canonicalRemaining!.Id.Should().Be(profile.Id);
        _ = canonicalRemaining.Points.Should().Be(400L);
        _ = canonicalRemaining.WatchTimeSeconds.Should().Be(600L);
        _ = canonicalRemaining.ChatXp.Should().Be(150L);
        _ = canonicalRemaining.HasEverFollowed.Should().BeTrue();

        // Re-linking immediately after disconnect is blocked by cooldown
        ViewerIdentityLinkResult relinkBlocked = await service.ConnectIdentityAsync(workspaceId, profile.Id, "twitch", "tw-1", cancellationToken: ct);
        _ = relinkBlocked.Succeeded.Should().BeFalse();

        // After cooldown expires, re-linking succeeds
        timeProvider.Advance(TimeSpan.FromHours(24));
        ViewerIdentityLinkResult relinked = await service.ConnectIdentityAsync(workspaceId, profile.Id, "twitch", "tw-1", cancellationToken: ct);
        _ = relinked.Succeeded.Should().BeTrue();
        _ = relinked.RemovedOrphanedProfile.Should().BeTrue();

        IReadOnlyList<WorkspaceViewerIdentity> identities = await service.GetIdentitiesAsync(workspaceId, profile.Id, ct);
        _ = identities.Should().HaveCount(2);
    }

    #endregion

    /// <summary>
    /// Configurable <see cref="IActiveEngagementContributor"/> test double.
    /// </summary>
    /// <param name="initialResult">Initial active-engagement result returned by the contributor.</param>
    private sealed class StubEngagementContributor(ActiveEngagementCheckResult initialResult) : IActiveEngagementContributor
    {
        /// <summary>
        /// Gets or sets the next result returned by <see cref="CheckActiveEngagementAsync"/>.
        /// </summary>
        public ActiveEngagementCheckResult NextResult { get; set; } = initialResult;

        /// <summary>
        /// Gets the number of times <see cref="CheckActiveEngagementAsync"/> was invoked.
        /// </summary>
        public int CallCount { get; private set; }

        /// <inheritdoc/>
        public ValueTask<ActiveEngagementCheckResult> CheckActiveEngagementAsync(
            Guid workspaceId,
            Guid viewerProfileId,
            string? platformId = null,
            string? platformUserId = null,
            CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            return ValueTask.FromResult(this.NextResult);
        }
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltySettingsStore"/> test double.
    /// </summary>
    private sealed class InMemorySettingsStore : ILoyaltySettingsStore
    {
        /// <summary>
        /// Stored workspace loyalty settings keyed by workspace identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltySettings> _settings = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceLoyaltySettings? s) ? s : new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Values.Where(x => x.IsLoyaltyEnabled).Select(x => x.WorkspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// In-memory <see cref="IAuditLogService"/> test double.
    /// </summary>
    private sealed class InMemoryAuditLogService : IAuditLogService
    {
        /// <summary>
        /// Gets the recorded audit log entries.
        /// </summary>
        public List<WorkspaceAuditLog> Entries { get; } = [];

        /// <inheritdoc/>
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this.Entries.Where(x => x.WorkspaceId == workspaceId).OrderByDescending(x => x.TimestampUtc).Take(count)]);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> test double modeling canonical profiles and linked identities.
    /// </summary>
    /// <param name="timeProvider">Time provider used for timestamps.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes identifiers to lowercase invariant.")]
    private sealed class InMemoryIdentityStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>
        /// Stored canonical viewer profiles keyed by profile identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Stored viewer identities keyed by normalized <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), WorkspaceViewerIdentity> _identities = [];

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            return !this._identities.TryGetValue(key, out WorkspaceViewerIdentity? identity)
                || !this._profiles.TryGetValue(identity.ViewerProfileId, out WorkspaceViewerProfile? profile)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(ToProfile(profile, identity));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default)
        {
            string normPlat = platformId.Trim().ToLowerInvariant();
            string normLogin = login.Trim().ToLowerInvariant();
            WorkspaceViewerIdentity? identity = this._identities.Values.FirstOrDefault(i => i.WorkspaceId == workspaceId && i.PlatformId == normPlat && i.NormalizedLogin == normLogin);
            return ValueTask.FromResult(identity is not null && this._profiles.TryGetValue(identity.ViewerProfileId, out WorkspaceViewerProfile? p) ? ToProfile(p, identity) : null);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            DateTimeOffset now = timeProvider.GetUtcNow();
            if (!this._identities.TryGetValue(key, out WorkspaceViewerIdentity? identity))
            {
                WorkspaceViewerProfile profile = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    LastKnownLogin = login.Trim().ToLowerInvariant(),
                    LastKnownDisplayName = displayName.Trim(),
                    UpdatedAtUtc = now,
                };
                identity = new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = profile.Id,
                    PlatformId = key.Item2,
                    PlatformUserId = key.Item3,
                    NormalizedLogin = profile.LastKnownLogin,
                    DisplayName = profile.LastKnownDisplayName,
                    IsPrimary = true,
                    LinkedAtUtc = now,
                };
                profile.Identities.Add(identity);
                this._profiles[profile.Id] = profile;
                this._identities[key] = identity;
                return ValueTask.FromResult(ToProfile(profile, identity));
            }

            WorkspaceViewerProfile existing = this._profiles[identity.ViewerProfileId];
            identity.NormalizedLogin = login.Trim().ToLowerInvariant();
            identity.DisplayName = displayName.Trim();
            existing.UpdatedAtUtc = now;
            return ValueTask.FromResult(ToProfile(existing, identity));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            if (this._identities.TryGetValue(key, out WorkspaceViewerIdentity? identity))
            {
                WorkspaceViewerProfile profile = this._profiles[identity.ViewerProfileId];
                profile.WatchTimeSeconds += watchTimeSecondsDelta;
                profile.ChatXp += chatXpDelta;
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default)
        {
            foreach (ViewerIdentityFlushItem item in items)
            {
                (Guid, string, string) key = NormalizeKey(item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                if (this._identities.TryGetValue(key, out WorkspaceViewerIdentity? identity))
                {
                    identity.NormalizedLogin = item.LastKnownLogin;
                    identity.DisplayName = item.LastKnownDisplayName;
                    WorkspaceViewerProfile profile = this._profiles[identity.ViewerProfileId];
                    if (identity.IsPrimary)
                    {
                        profile.LastKnownLogin = item.LastKnownLogin;
                        profile.LastKnownDisplayName = item.LastKnownDisplayName;
                    }
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            WorkspaceViewerIdentity identity = this._identities[key];
            WorkspaceViewerProfile profile = this._profiles[identity.ViewerProfileId];
            bool first = !profile.HasEverFollowed;
            profile.HasEverFollowed = true;
            profile.FirstFollowedAtUtc ??= followedAtUtc;
            return ValueTask.FromResult(new FollowRecordResult(first, profile.FirstFollowedAtUtc.Value, ToProfile(profile, identity)));
        }

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            DateTimeOffset now = timeProvider.GetUtcNow();
            if (!this._identities.TryGetValue(key, out WorkspaceViewerIdentity? identity))
            {
                WorkspaceViewerProfile profile = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Points = points, UpdatedAtUtc = now };
                identity = new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ViewerProfileId = profile.Id, PlatformId = key.Item2, PlatformUserId = key.Item3, IsPrimary = true, LinkedAtUtc = now };
                profile.Identities.Add(identity);
                this._profiles[profile.Id] = profile;
                this._identities[key] = identity;
                return ValueTask.FromResult(ToProfile(profile, identity));
            }

            WorkspaceViewerProfile existing = this._profiles[identity.ViewerProfileId];
            existing.Points = points;
            existing.UpdatedAtUtc = now;
            return ValueTask.FromResult(ToProfile(existing, identity));
        }

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.TryGetValue(NormalizeKey(workspaceId, platformId, platformUserId), out WorkspaceViewerIdentity? id) ? (Guid?)id.ViewerProfileId : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) && p.WorkspaceId == workspaceId ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) && p.WorkspaceId == workspaceId ? p : null);

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._profiles.TryGetValue(targetProfileId, out WorkspaceViewerProfile? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult(new ViewerIdentityLinkResult(false, "Target profile not found."));
            }

            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            if (this._identities.TryGetValue(key, out WorkspaceViewerIdentity? existing))
            {
                if (existing.ViewerProfileId == targetProfileId)
                {
                    return ValueTask.FromResult(new ViewerIdentityLinkResult(false, "Already linked."));
                }

                WorkspaceViewerProfile source = this._profiles[existing.ViewerProfileId];
                if (source.Identities.Count > 1)
                {
                    return ValueTask.FromResult(new ViewerIdentityLinkResult(false, "Already linked to another multi-identity profile."));
                }

                _ = source.Identities.Remove(existing);
                _ = this._profiles.Remove(source.Id);
                existing.ViewerProfileId = target.Id;
                existing.IsPrimary = false;
                existing.LinkedAtUtc = linkedAtUtc;
                target.Identities.Add(existing);
                return ValueTask.FromResult(new ViewerIdentityLinkResult(true, null, target.Id, existing, true));
            }

            WorkspaceViewerIdentity created = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = target.Id,
                PlatformId = key.Item2,
                PlatformUserId = key.Item3,
                NormalizedLogin = (login ?? string.Empty).Trim().ToLowerInvariant(),
                DisplayName = (displayName ?? string.Empty).Trim(),
                IsPrimary = false,
                LinkedAtUtc = linkedAtUtc,
            };
            target.Identities.Add(created);
            this._identities[key] = created;
            return ValueTask.FromResult(new ViewerIdentityLinkResult(true, null, target.Id, created, false));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? profile) || profile.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult(new ViewerIdentityUnlinkResult(false, "Profile not found."));
            }

            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            if (!this._identities.TryGetValue(key, out WorkspaceViewerIdentity? identity) || identity.ViewerProfileId != viewerProfileId)
            {
                return ValueTask.FromResult(new ViewerIdentityUnlinkResult(false, "Identity not linked."));
            }

            if (profile.Identities.Count <= 1)
            {
                return ValueTask.FromResult(new ViewerIdentityUnlinkResult(false, "Last identity guard."));
            }

            WorkspaceViewerIdentity? promoted = null;
            if (identity.IsPrimary)
            {
                promoted = profile.Identities.First(i => i.Id != identity.Id);
                promoted.IsPrimary = true;
            }

            profile.LastIdentityUnlinkedAtUtc = unlinkedAtUtc;
            _ = profile.Identities.Remove(identity);

            WorkspaceViewerProfile fresh = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                LastKnownLogin = identity.NormalizedLogin,
                LastKnownDisplayName = identity.DisplayName,
                UpdatedAtUtc = unlinkedAtUtc,
            };
            identity.ViewerProfileId = fresh.Id;
            identity.IsPrimary = true;
            identity.LastUnlinkedAtUtc = unlinkedAtUtc;
            fresh.Identities.Add(identity);
            this._profiles[fresh.Id] = fresh;

            return ValueTask.FromResult(new ViewerIdentityUnlinkResult(true, null, profile.Id, fresh.Id, identity, promoted));
        }

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <summary>
        /// Normalizes a composite viewer identity key.
        /// </summary>
        private static (Guid, string, string) NormalizeKey(Guid workspaceId, string platformId, string platformUserId) =>
            (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());

        /// <summary>
        /// Projects a canonical profile and identity into a <see cref="ViewerLoyaltyProfile"/> snapshot.
        /// </summary>
        private static ViewerLoyaltyProfile ToProfile(WorkspaceViewerProfile p, WorkspaceViewerIdentity i) =>
            new(p.Id, p.WorkspaceId, i.PlatformId, i.PlatformUserId, i.NormalizedLogin, i.DisplayName, p.Points, p.WatchTimeSeconds, p.ChatXp, p.UpdatedAtUtc, p.HasEverFollowed, p.FirstFollowedAtUtc, p.LastActivityAtUtc);
    }
}
