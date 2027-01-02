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

using FluentAssertions;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Migration;
using StreamActions.Core.Permissions;
using StreamActions.Core.Quotes;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Migration;

/// <summary>
/// Unit tests for <see cref="BotMigrationService"/> covering preview dispatch, commit persistence,
/// conflict resolution (<see cref="BotMigrationConflictResolution.SkipExisting"/> vs <see cref="BotMigrationConflictResolution.OverwriteExisting"/>),
/// Action Block promotion, permissions, secrets with host overrides, and item exclusions.
/// </summary>
public sealed class BotMigrationServiceTests
{
    #region CommitAsync

    /// <summary>
    /// Verifies that <see cref="BotMigrationService.CommitAsync"/> persists commands, permissions, promoted Action Blocks,
    /// secrets with host overrides, timers, counters, quotes, viewers, ranks, and key-value entries.
    /// </summary>
    [Fact]
    [Trait("Member", "CommitAsync")]
    public async Task CommitAsyncWhenFullPlanApprovedPersistsAllCategoriesAndActionBlocks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeMigrationStores stores = new();
        BotMigrationService service = stores.CreateService();

        BotMigrationPlan plan = BuildSamplePlan();
        BotMigrationCommitOptions options = new(
            ConflictResolution: BotMigrationConflictResolution.SkipExisting,
            SecretHostPatternOverrides: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["manual_token"] = ["override.example.com"],
            });

        BotMigrationCommitResult result = await service.CommitAsync(workspaceId, plan, options, ct);

        _ = result.CommandsImported.Should().Be(2);
        _ = result.ActionBlocksImported.Should().Be(1);
        _ = result.TimersImported.Should().Be(1);
        _ = result.CountersImported.Should().Be(1);
        _ = result.QuotesImported.Should().Be(1);
        _ = result.SecretsImported.Should().Be(1);
        _ = result.SecretsSkipped.Should().Be(1);
        _ = result.ViewersImported.Should().Be(1);
        _ = result.RanksImported.Should().Be(1);
        _ = result.KeyValuesImported.Should().Be(1);
        _ = result.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.SecretHostAllowlistPending);

        _ = stores.Commands.Should().ContainSingle(static c => c.Trigger == "greet");
        _ = stores.Profiles.Should().ContainSingle(static p => p.Name == "On !raidcmd" && p.Trigger.TriggerId == BuiltInTriggerIds.ChatCommand && p.Trigger.CommandTrigger == "raidcmd");
        _ = stores.Tasks.Should().ContainSingle(t => t.Name == "Command: !raidcmd" && t.Id == stores.Profiles[0].AttachedTaskId);

        PermissionGroup modGroup = stores.Groups.Single(static g => g.MappedPlatformDesignation == "moderator");
        PermissionGroup broadcasterGroup = stores.Groups.Single(static g => g.MappedPlatformDesignation == "broadcaster");
        _ = stores.Grants.Should().Contain(g => g.GroupId == modGroup.Id && g.PermissionKey == "command.greet" && g.State == PermissionState.Allow);
        _ = stores.Grants.Should().Contain(g => g.GroupId == broadcasterGroup.Id && g.PermissionKey == "command.raidcmd" && g.State == PermissionState.Allow);
        _ = stores.Grants.Should().Contain(g => g.GroupId == broadcasterGroup.Id && g.PermissionKey == "action.twitch.raids.start" && g.State == PermissionState.Allow);
        _ = stores.Grants.Should().NotContain(g => g.GroupId == modGroup.Id && g.PermissionKey == "action.twitch.raids.start");

        _ = stores.Secrets.Should().ContainKey("manual_token");
        _ = stores.Secrets["manual_token"].Hosts.Should().Equal("override.example.com");

        WorkspaceLoyaltySettings settings = await stores.GetOrDefaultAsync(workspaceId, ct);
        List<LoyaltyRankTier>? tiers = JsonSerializer.Deserialize<List<LoyaltyRankTier>>(settings.RankTiersJson);
        _ = tiers.Should().ContainSingle().Which.Title.Should().Be("Regular");
    }

    /// <summary>
    /// Verifies <see cref="BotMigrationConflictResolution.SkipExisting"/> preserves existing records while
    /// <see cref="BotMigrationConflictResolution.OverwriteExisting"/> replaces them, honoring exclusions and category toggles.
    /// </summary>
    [Fact]
    [Trait("Member", "CommitAsync")]
    public async Task CommitAsyncWhenConflictsExistHonorsSkipAndOverwriteAndExclusions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeMigrationStores stores = new();
        BotMigrationService service = stores.CreateService();

        await stores.UpsertAsync(new CustomCommand
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Trigger = "greet",
            RoutineJson = CommandRoutine.FromPlainText("Original").ToJson(),
            IsEnabled = true,
        }, ct);

        BotMigrationPlan plan = BuildSamplePlan();

        BotMigrationCommitResult skipResult = await service.CommitAsync(
            workspaceId,
            plan,
            new BotMigrationCommitOptions(
                ConflictResolution: BotMigrationConflictResolution.SkipExisting,
                ImportTimers: false,
                ExcludedItemKeys: new HashSet<string>(StringComparer.Ordinal) { "command:raidcmd" }),
            ct);

        _ = skipResult.CommandsSkipped.Should().Be(2);
        _ = skipResult.CommandsImported.Should().Be(0);
        _ = skipResult.TimersImported.Should().Be(0);
        _ = CommandRoutine.Parse(stores.Commands.Single().RoutineJson).GetChatMessages().Should().Equal("Original");

        BotMigrationCommitResult overwriteResult = await service.CommitAsync(
            workspaceId,
            plan,
            new BotMigrationCommitOptions(
                ConflictResolution: BotMigrationConflictResolution.OverwriteExisting,
                ImportTimers: false,
                ExcludedItemKeys: new HashSet<string>(StringComparer.Ordinal) { "command:raidcmd" }),
            ct);

        _ = overwriteResult.CommandsImported.Should().Be(1);
        _ = CommandRoutine.Parse(stores.Commands.Single().RoutineJson).GetChatMessages().Should().Equal("Hello {sender}!");
    }

    #endregion CommitAsync

    #region Private Helpers

    /// <summary>
    /// Creates a representative multi-category <see cref="BotMigrationPlan"/> for commit verification.
    /// </summary>
    /// <returns>Sample migration plan.</returns>
    private static BotMigrationPlan BuildSamplePlan() => new(
        Source: LegacyBotSource.PhantomBot,
        SourceLabel: "PhantomBot (Test)",
        Commands:
        [
            new ImportedCommandPlan(
                ItemKey: "command:greet",
                Trigger: "greet",
                ResponseTemplate: "Hello {sender}!",
                Aliases: ["hi"],
                RequiredDesignations: PlatformUserDesignations.Moderator),
            new ImportedCommandPlan(
                ItemKey: "command:raidcmd",
                Trigger: "raidcmd",
                ResponseTemplate: "/raid {1}",
                Aliases: [],
                RequiredDesignations: PlatformUserDesignations.Broadcaster,
                PromoteToActionBlock: true,
                RequiredActionPermissionKey: "action.twitch.raids.start",
                BroadcasterOnly: true,
                PromotedActionBlocks: [new PlatformActionBlock("twitch.api.raids.start", new Dictionary<string, string> { ["target_login"] = "{1}" })]),
        ],
        Timers: [new ImportedTimerPlan("timer:1", "General", "/me hello", 300, 5, true)],
        Counters: [new ImportedCounterPlan("counter:deaths:PerGame:Halo", "deaths", 7, CounterScopeMode.PerGame, "Halo")],
        Quotes: [new ImportedQuotePlan("quote:1", "Ship it!", "Alice", "Dev", DateTimeOffset.UnixEpoch, 1)],
        Secrets:
        [
            new ImportedSecretPlan("secret:manual_token", "manual_token", "secret-val", [], "manual"),
            new ImportedSecretPlan("secret:missing_host", "missing_host", "secret-val-2", [], "broken"),
        ],
        Viewers: [new ImportedViewerProfilePlan("viewer:twitch:alice", "twitch", "alice", "alice", "Alice", Points: 100, WatchTimeSeconds: 600)],
        Ranks: [new ImportedRankTierPlan("rank:10:Regular", 10, "Regular", 36000)],
        KeyValues: [new ImportedKeyValuePlan("kv:custom:default:k1", "custom", "default", "k1", "v1")],
        ActionBlocks: [],
        Diagnostics: [],
        SkippedTables: []);

    /// <summary>
    /// Minimal in-memory implementation of all migration target stores for fast isolated unit testing.
    /// </summary>
    private sealed class FakeMigrationStores :
        ICommandRepository,
        IPermissionStore,
        ITimerRepository,
        ICounterStore,
        IQuoteStore,
        ISecretVault,
        IViewerProfileStore,
        ILoyaltySettingsStore,
        IWorkspaceKeyValueStore,
        IActionBlockStore
    {
        /// <summary>Stored custom commands.</summary>
        public List<CustomCommand> Commands { get; } = [];

        /// <summary>Stored permission groups.</summary>
        public List<PermissionGroup> Groups { get; } = [];

        /// <summary>Stored permission grants.</summary>
        public List<PermissionGrant> Grants { get; } = [];

        /// <summary>Stored timers.</summary>
        public List<WorkspaceTimer> Timers { get; } = [];

        /// <summary>Stored counters.</summary>
        public Dictionary<(string, CounterScopeMode, string), WorkspaceCounterInfo> Counters { get; } = [];

        /// <summary>Stored quotes.</summary>
        public List<WorkspaceQuote> Quotes { get; } = [];

        /// <summary>Stored secrets keyed by secret name.</summary>
        public Dictionary<string, (string Value, List<string> Hosts)> Secrets { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Stored viewer profiles keyed by lowercase login.</summary>
        public Dictionary<string, ViewerLoyaltyProfile> Viewers { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Stored loyalty settings.</summary>
        public WorkspaceLoyaltySettings? LoyaltySettings { get; set; }

        /// <summary>Stored key-value entries.</summary>
        public Dictionary<(string, string, string), string> KeyValues { get; } = [];

        /// <summary>Stored Action Block tasks.</summary>
        public List<WorkspaceActionBlockTask> Tasks { get; } = [];

        /// <summary>Stored Action Block profiles.</summary>
        public List<WorkspaceActionBlockProfile> Profiles { get; } = [];

        /// <summary>Creates a <see cref="BotMigrationService"/> wired to this fake store set.</summary>
        /// <returns>Configured <see cref="BotMigrationService"/>.</returns>
        public BotMigrationService CreateService() => new(
            [],
            this,
            this,
            this,
            this,
            this,
            this,
            this,
            this,
            this,
            this);

        #region ICommandRepository

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>(this.Commands);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Commands.FirstOrDefault(c => string.Equals(c.Trigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default)
        {
            _ = this.Commands.RemoveAll(c => c.Id == command.Id);
            this.Commands.Add(command);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        ValueTask ICommandRepository.DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken)
        {
            _ = this.Commands.RemoveAll(c => c.Id == commandId);
            return ValueTask.CompletedTask;
        }

        #endregion ICommandRepository

        #region IPermissionStore

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            if (this.Groups.Count > 0)
            {
                return ValueTask.CompletedTask;
            }

            foreach ((string name, string designation) in new[]
            {
                ("Broadcaster", "broadcaster"),
                ("Moderator", "moderator"),
                ("VIP", "vip"),
                ("Subscriber", "subscriber"),
                ("Regular", "regular"),
                ("Follower", "follower"),
                ("Everyone", "everyone"),
            })
            {
                this.Groups.Add(new PermissionGroup
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Name = name,
                    MappedPlatformDesignation = designation,
                });
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>(this.Groups);

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default)
        {
            _ = this.Grants.RemoveAll(g => g.GroupId == groupId && string.Equals(g.PermissionKey, permissionKey, StringComparison.OrdinalIgnoreCase));
            this.Grants.Add(new PermissionGrant { Id = Guid.CreateVersion7(), GroupId = groupId, PermissionKey = permissionKey, State = state });
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([.. this.Grants.Where(g => g.GroupId == groupId)]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion IPermissionStore

        #region ITimerRepository

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>(this.Timers);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Timers.FirstOrDefault(t => t.Id == timerId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Timers.FirstOrDefault(t => string.Equals(t.CommandTrigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default)
        {
            _ = this.Timers.RemoveAll(t => t.Id == timer.Id);
            this.Timers.Add(timer);
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc/>
        ValueTask ITimerRepository.DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken)
        {
            _ = this.Timers.RemoveAll(t => t.Id == timerId);
            return ValueTask.CompletedTask;
        }

        #endregion ITimerRepository

        #region ICounterStore

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Counters.TryGetValue((counterName, scopeMode, gameCategory), out WorkspaceCounterInfo? c) ? c : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([.. this.Counters.Values]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            WorkspaceCounterInfo info = new(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, value, DateTimeOffset.UtcNow);
            this.Counters[(counterName, scopeMode, gameCategory)] = info;
            return ValueTask.FromResult(info);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion ICounterStore

        #region IQuoteStore

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote> AddQuoteAsync(Guid workspaceId, string text, string authorDisplayName, string? gameCategory, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote quote = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                QuoteNumber = this.Quotes.Count + 1,
                Text = text,
                AuthorDisplayName = authorDisplayName,
                GameCategory = gameCategory,
                CreatedAtUtc = createdAtUtc,
            };
            this.Quotes.Add(quote);
            return ValueTask.FromResult(quote);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>(this.Quotes);

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetByNumberAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(Guid workspaceId, string query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> EditQuoteAsync(Guid workspaceId, int quoteNumber, string newText, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote? found = this.Quotes.FirstOrDefault(q => q.QuoteNumber == quoteNumber);
            found?.Text = newText;

            return ValueTask.FromResult(found);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteQuoteAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion IQuoteStore

        #region ISecretVault

        /// <inheritdoc/>
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Secrets.TryGetValue(secretName, out (string Value, List<string> Hosts) entry) ? entry.Value : null);

        /// <inheritdoc/>
        public ValueTask SetSecretAsync(Guid workspaceId, string secretName, string plaintextValue, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, CancellationToken cancellationToken = default)
        {
            this.Secrets[secretName] = (plaintextValue, [.. allowedHostPatterns]);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([.. this.Secrets.Select(s => new WorkspaceSecretMetadata(Guid.Empty, workspaceId, s.Key, s.Value.Hosts, CredentialStatus.Active, null, false, DateTimeOffset.UtcNow, true))]);

        /// <inheritdoc/>
        public ValueTask UpdateSecretPolicyAsync(Guid workspaceId, string secretName, IReadOnlyCollection<string> allowedHostPatterns, DateTimeOffset? expiresAtUtc = null, string? newPlaintextValue = null, bool broadcasterConfirmed = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion ISecretVault

        #region IViewerProfileStore

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Viewers.TryGetValue(login, out ViewerLoyaltyProfile? p) ? p : null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            if (!this.Viewers.TryGetValue(login, out ViewerLoyaltyProfile? p))
            {
                p = new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, DateTimeOffset.UtcNow);
                this.Viewers[login] = p;
            }

            return ValueTask.FromResult(p);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile p = this.Viewers[platformUserId] with { Points = points };
            this.Viewers[platformUserId] = p;
            return ValueTask.FromResult(p);
        }

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile p = this.Viewers[platformUserId];
            this.Viewers[platformUserId] = p with { WatchTimeSeconds = p.WatchTimeSeconds + watchTimeSecondsDelta, ChatXp = p.ChatXp + chatXpDelta };
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion IViewerProfileStore

        #region ILoyaltySettingsStore

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.LoyaltySettings);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.LoyaltySettings ?? new WorkspaceLoyaltySettings { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this.LoyaltySettings = settings;
            return ValueTask.FromResult(settings);
        }

        #endregion ILoyaltySettingsStore

        #region IWorkspaceKeyValueStore

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this.KeyValues.TryGetValue((table, section, variable), out string? val) ? val : defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            this.KeyValues[(table, section, variable)] = value?.ToString() ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) => throw new NotSupportedException();

        #endregion IWorkspaceKeyValueStore

        #region IActionBlockStore

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>(this.Tasks);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.FirstOrDefault(t => t.Id == taskId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            _ = this.Tasks.RemoveAll(t => t.Id == task.Id);
            this.Tasks.Add(task);
            return ValueTask.FromResult(task);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>(this.Profiles);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>(this.Profiles);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.FirstOrDefault(p => p.Id == profileId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            _ = this.Profiles.RemoveAll(p => p.Id == profile.Id);
            this.Profiles.Add(profile);
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion IActionBlockStore
    }

    #endregion Private Helpers
}
