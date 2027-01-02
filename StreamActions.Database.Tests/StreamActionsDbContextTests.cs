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

using Doka.EntityFrameworkCore.MySql;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Scripting;
using StreamActions.Core.Triggers;
using StreamActions.Database.Providers;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class StreamActionsDbContextTests
{
    #region OnModelCreating
    [Theory]
    [Trait("Member", "OnModelCreating")]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.Postgres)]
    [InlineData(DatabaseProvider.MySql)]
    [InlineData(DatabaseProvider.MariaDb)]
    [InlineData(DatabaseProvider.SqlServer)]
    public void OnModelCreating_ModelValidation_SucceedsForAllProviders(DatabaseProvider provider)
    {
        using StreamActionsDbContext context = CreateProviderContext(provider);

        IModelValidator validator = context.GetService<IModelValidator>();
        IDiagnosticsLogger<DbLoggerCategory.Model.Validation> logger = context.GetService<IDiagnosticsLogger<DbLoggerCategory.Model.Validation>>();
        IModel designTimeModel = context.GetService<IDesignTimeModel>().Model;

        Action validate = () => validator.Validate(designTimeModel, logger);
        _ = validate.Should().NotThrow();
        _ = designTimeModel.GetEntityTypes().Should().HaveCount(77);
    }

    [Theory]
    [Trait("Member", "OnModelCreating")]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.Postgres)]
    [InlineData(DatabaseProvider.MySql)]
    [InlineData(DatabaseProvider.MariaDb)]
    [InlineData(DatabaseProvider.SqlServer)]
    public void OnModelCreating_MapsAllExpectedEntityTypes_AcrossAllProviderContexts(DatabaseProvider provider)
    {
        using StreamActionsDbContext context = CreateProviderContext(provider);

        IModelValidator validator = context.GetService<IModelValidator>();
        IDiagnosticsLogger<DbLoggerCategory.Model.Validation> logger = context.GetService<IDiagnosticsLogger<DbLoggerCategory.Model.Validation>>();
        IModel designTimeModel = context.GetService<IDesignTimeModel>().Model;

        Action validate = () => validator.Validate(designTimeModel, logger);
        _ = validate.Should().NotThrow();

        Type[] mappedClrTypes = [.. designTimeModel.GetEntityTypes().Select(static et => et.ClrType)];
        _ = mappedClrTypes.Should().HaveCount(77);

        Type[] expectedEntityTypes =
        [
            typeof(ClusterNodeEntity),
            typeof(ClusterPartitionLeaseEntity),
            typeof(PlatformConduitStateEntity),
            typeof(PlatformShardLeaseEntity),
            typeof(PanelUser),
            typeof(PanelUserMfaCredential),
            typeof(PanelUserSession),
            typeof(UserLoginIdentity),
            typeof(ExternalOidcProvider),
            typeof(Workspace),
            typeof(WorkspacePlatform),
            typeof(WorkspacePlatformRoleRoster),
            typeof(WorkspaceAuditLog),
            typeof(WorkspaceBackupJob),
            typeof(WorkspaceKeyValueEntry),
            typeof(WorkspaceSecret),
            typeof(WorkspaceVerifierToken),
            typeof(PermissionGroup),
            typeof(PermissionGroupMember),
            typeof(PermissionGrant),
            typeof(UserPermissionOverride),
            typeof(WorkspaceGlobalGroupAssignment),
            typeof(PlatformCredential),
            typeof(PluginState),
            typeof(PluginRepositoryEntity),
            typeof(PluginTrustedKeyEntity),
            typeof(CustomCommand),
            typeof(WorkspaceCommandGroup),
            typeof(WorkspaceKeyword),
            typeof(WorkspaceCounter),
            typeof(WorkspaceTimer),
            typeof(WorkspaceCountdownTimer),
            typeof(WorkspaceCountdownTimerPlatformTrigger),
            typeof(WorkspaceCountdownTimerHistoryEntry),
            typeof(WorkspaceEventSettings),
            typeof(ProcessedPlatformEvent),
            typeof(WorkspaceViewerProfile),
            typeof(WorkspaceViewerIdentity),
            typeof(WorkspaceLoyaltyStoreItem),
            typeof(WorkspaceLoyaltySettings),
            typeof(WorkspaceLoyaltyRedemption),
            typeof(WorkspaceEngagementSettings),
            typeof(WorkspaceQuote),
            typeof(WorkspaceViewerQueue),
            typeof(WorkspaceViewerQueueEntry),
            typeof(WorkspacePoll),
            typeof(WorkspacePollOption),
            typeof(WorkspacePollVote),
            typeof(WorkspaceRaffle),
            typeof(WorkspaceRaffleEntry),
            typeof(WorkspaceRaffleWinner),
            typeof(WorkspaceSongRequestSettings),
            typeof(WorkspaceSongQueueItem),
            typeof(WorkspaceSongBackupItem),
            typeof(WorkspaceSongBlocklistEntry),
            typeof(WorkspaceBettingPool),
            typeof(WorkspaceBettingOption),
            typeof(WorkspaceBettingWager),
            typeof(WorkspaceMinigameSettings),
            typeof(InstanceSettings),
            typeof(ExternalHttpAllowlistEntry),
            typeof(CurrencyExchangeRateCacheEntry),
            typeof(WorkspaceActionBlockTask),
            typeof(WorkspaceActionBlockProfile),
            typeof(WorkspaceScript),
            typeof(WorkspaceModerationSettings),
            typeof(ModerationFilterRule),
            typeof(UserModerationRecord),
            typeof(ModerationPermit),
            typeof(BlocklistSubscription),
            typeof(WorkspaceObsConnection),
            typeof(WorkspaceExternalTrigger),
            typeof(WorkspaceMediaAsset),
            typeof(WorkspaceOverlay),
            typeof(WorkspaceOverlayCupState),
            typeof(WorkspaceAnnouncementQueueState),
            typeof(WorkspaceAnnouncementQueueItem),
        ];

        _ = mappedClrTypes.Should().BeEquivalentTo(expectedEntityTypes);

        IEntityType commandGroupType = designTimeModel.FindEntityType(typeof(WorkspaceCommandGroup))!;
        _ = commandGroupType.FindProperty(nameof(WorkspaceCommandGroup.DefaultPermissionKey)).Should().NotBeNull();
        _ = commandGroupType.FindProperty(nameof(WorkspaceCommandGroup.DefaultGlobalCooldownSeconds)).Should().NotBeNull();
        _ = commandGroupType.FindProperty(nameof(WorkspaceCommandGroup.DefaultUserCooldownSeconds)).Should().NotBeNull();
        _ = commandGroupType.FindProperty(nameof(WorkspaceCommandGroup.DefaultCostPoints)).Should().NotBeNull();
        _ = commandGroupType.FindProperty(nameof(WorkspaceCommandGroup.GameRestriction)).Should().NotBeNull();

        IEntityType keywordType = designTimeModel.FindEntityType(typeof(WorkspaceKeyword))!;
        _ = keywordType.FindProperty(nameof(WorkspaceKeyword.IgnoreUserMentions)).Should().NotBeNull();
        _ = keywordType.FindProperty(nameof(WorkspaceKeyword.GameRestriction)).Should().NotBeNull();
        _ = keywordType.FindProperty(nameof(WorkspaceKeyword.RequiredPermissionKey)).Should().NotBeNull();

        IEntityType eventSettingsType = designTimeModel.FindEntityType(typeof(WorkspaceEventSettings))!;
        _ = eventSettingsType.FindProperty(nameof(WorkspaceEventSettings.LurkSuppressMentions)).Should().NotBeNull();
        _ = eventSettingsType.FindProperty(nameof(WorkspaceEventSettings.LurkExcludeFromRandomChatter)).Should().NotBeNull();
        _ = eventSettingsType.FindProperty(nameof(WorkspaceEventSettings.LurkMessageTemplate)).Should().NotBeNull();
        _ = eventSettingsType.FindProperty(nameof(WorkspaceEventSettings.UnlurkMessageTemplate)).Should().NotBeNull();
        _ = eventSettingsType.FindProperty(nameof(WorkspaceEventSettings.TriggerClipOnRaidShoutout)).Should().NotBeNull();

        IEntityType instanceSettingsType = designTimeModel.FindEntityType(typeof(InstanceSettings))!;
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.DefaultTheme)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.DefaultUiCulture)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.BroadcastMessage)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.BroadcastSeverity)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.BroadcastExpiresAtUtc)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.DismissedUnsignedPluginFingerprint)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.AppUpdateAutoScanEnabled)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.AppUpdateScanIntervalMinutes)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.PublicWebhookBaseUrl)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.PlatformShardingWorkspaceThreshold)).Should().NotBeNull();
        _ = instanceSettingsType.FindProperty(nameof(InstanceSettings.TwitchEventSubTransportMode)).Should().NotBeNull();

        IEntityType panelUserType = designTimeModel.FindEntityType(typeof(PanelUser))!;
        _ = panelUserType.FindProperty(nameof(PanelUser.PreferredTheme)).Should().NotBeNull();
        _ = panelUserType.FindProperty(nameof(PanelUser.PreferredCulture)).Should().NotBeNull();
        _ = panelUserType.FindProperty(nameof(PanelUser.DismissedAppUpdateVersion)).Should().NotBeNull();

        IEntityType workspaceType = designTimeModel.FindEntityType(typeof(Workspace))!;
        _ = workspaceType.FindProperty(nameof(Workspace.AllowAnonymousPublicPages)).Should().NotBeNull();
        _ = workspaceType.FindProperty(nameof(Workspace.AllowViewerLogin)).Should().NotBeNull();
    }

    [Fact]
    [Trait("Member", "OnConfiguring")]
    public void OnConfiguring_DefaultsToNoTracking()
    {
        using TestSqliteContextFactory factory = new();
        using StreamActionsDbContext context = factory.CreateDbContext();

        _ = context.ChangeTracker.QueryTrackingBehavior.Should().Be(QueryTrackingBehavior.NoTracking);
    }

    [Fact]
    [Trait("Member", "OnModelCreating")]
    public async Task CascadeDelete_WhenWorkspaceDeleted_DeletesOwnedEntities()
    {
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(TestContext.Current.CancellationToken);

        Guid groupId = Guid.CreateVersion7();

        await using (StreamActionsDbContext writeContext = factory.CreateDbContext())
        {
            _ = writeContext.CustomCommands.Add(new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Trigger = "!ping",
                AliasesJson = "[]",
                RoutineJson = "{}",
                IsEnabled = true,
            });

            _ = writeContext.PermissionGroups.Add(new PermissionGroup
            {
                Id = groupId,
                WorkspaceId = workspaceId,
                Name = "Moderators",
            });

            _ = writeContext.PermissionGrants.Add(new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                GroupId = groupId,
                PermissionKey = "commands.manage",
                State = PermissionState.Allow,
            });

            Guid viewerProfileId = Guid.CreateVersion7();
            _ = writeContext.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
            {
                Id = viewerProfileId,
                WorkspaceId = workspaceId,
                LastKnownLogin = "viewer1",
                LastKnownDisplayName = "Viewer1",
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = writeContext.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = viewerProfileId,
                PlatformId = "twitch",
                PlatformUserId = "v1",
                NormalizedLogin = "viewer1",
                DisplayName = "Viewer1",
                IsPrimary = true,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });

            Guid queueId = Guid.CreateVersion7();
            _ = writeContext.WorkspaceQuotes.Add(new WorkspaceQuote
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                QuoteNumber = 1,
                Text = "Cascade quote",
                AuthorDisplayName = "Streamer",
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = writeContext.WorkspaceViewerQueues.Add(new WorkspaceViewerQueue
            {
                Id = queueId,
                WorkspaceId = workspaceId,
                Title = "Cascade Queue",
                Slug = "cascade-queue",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Entries =
                {
                    new WorkspaceViewerQueueEntry
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        QueueId = queueId,
                        PlatformId = "twitch",
                        PlatformUserId = "v1",
                        DisplayName = "Viewer1",
                        Position = 1,
                        JoinedAtUtc = DateTimeOffset.UtcNow,
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                    },
                },
            });

            Guid pollId = Guid.CreateVersion7();
            Guid pollOptionId = Guid.CreateVersion7();
            _ = writeContext.WorkspacePolls.Add(new WorkspacePoll
            {
                Id = pollId,
                WorkspaceId = workspaceId,
                Title = "Cascade Poll",
                Slug = "cascade-poll",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Options =
                {
                    new WorkspacePollOption
                    {
                        Id = pollOptionId,
                        WorkspaceId = workspaceId,
                        PollId = pollId,
                        OptionNumber = 1,
                        Label = "Yes",
                        NormalizedLabel = "yes",
                    },
                },
                Votes =
                {
                    new WorkspacePollVote
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PollId = pollId,
                        OptionId = pollOptionId,
                        ViewerProfileId = viewerProfileId,
                        PlatformId = "twitch",
                        PlatformUserId = "v1",
                        DisplayName = "Viewer1",
                        VotedAtUtc = DateTimeOffset.UtcNow,
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                    },
                },
            });

            Guid raffleId = Guid.CreateVersion7();
            _ = writeContext.WorkspaceRaffles.Add(new WorkspaceRaffle
            {
                Id = raffleId,
                WorkspaceId = workspaceId,
                Title = "Cascade Raffle",
                Slug = "cascade-raffle",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Entries =
                {
                    new WorkspaceRaffleEntry
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        RaffleId = raffleId,
                        ViewerProfileId = viewerProfileId,
                        PlatformId = "twitch",
                        PlatformUserId = "v1",
                        DisplayName = "Viewer1",
                        PurchasedEntries = 1,
                        EffectiveTickets = 1,
                        EnteredAtUtc = DateTimeOffset.UtcNow,
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                    },
                },
                Winners =
                {
                    new WorkspaceRaffleWinner
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        RaffleId = raffleId,
                        ViewerProfileId = viewerProfileId,
                        PlatformId = "twitch",
                        PlatformUserId = "v1",
                        DisplayName = "Viewer1",
                        DrawSequence = 1,
                        DrawnAtUtc = DateTimeOffset.UtcNow,
                    },
                },
            });

            _ = writeContext.WorkspaceSongRequestSettings.Add(new WorkspaceSongRequestSettings
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = writeContext.WorkspaceSongQueueItems.Add(new WorkspaceSongQueueItem
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                VideoId = "dQw4w9WgXcQ",
                Title = "Cascade Song",
                ChannelId = "UCuAXFkgsw1L7xaCfnd5JJOw",
                ChannelTitle = "Channel",
                DurationSeconds = 213,
                RequesterPlatformId = "twitch",
                RequesterPlatformUserId = "v1",
                RequesterDisplayName = "Viewer1",
                Position = 1,
                RequestedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = writeContext.WorkspaceSongBackupItems.Add(new WorkspaceSongBackupItem
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                VideoId = "9bZkp7q19f0",
                Title = "Backup Song",
                ChannelId = "UCrDkAvwRgEiUTj0huF2u4tA",
                ChannelTitle = "Channel",
                DurationSeconds = 252,
                SortOrder = 1,
                AddedAtUtc = DateTimeOffset.UtcNow,
            });
            _ = writeContext.WorkspaceSongBlocklistEntries.Add(new WorkspaceSongBlocklistEntry
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                EntryType = Core.SongRequests.SongBlocklistEntryType.VideoId,
                TargetId = "badVideo123",
                Reason = "Blocked",
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });

            Guid bettingPoolId = Guid.CreateVersion7();
            Guid bettingOptionId = Guid.CreateVersion7();
            _ = writeContext.WorkspaceBettingPools.Add(new WorkspaceBettingPool
            {
                Id = bettingPoolId,
                WorkspaceId = workspaceId,
                Title = "Cascade Bet",
                Slug = "cascade-bet",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Options =
                {
                    new WorkspaceBettingOption
                    {
                        Id = bettingOptionId,
                        WorkspaceId = workspaceId,
                        PoolId = bettingPoolId,
                        OptionNumber = 1,
                        Label = "Win",
                        NormalizedLabel = "win",
                    },
                },
                Wagers =
                {
                    new WorkspaceBettingWager
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PoolId = bettingPoolId,
                        OptionId = bettingOptionId,
                        ViewerProfileId = viewerProfileId,
                        PlatformId = "twitch",
                        PlatformUserId = "v1",
                        DisplayName = "Viewer1",
                        AmountPoints = 50,
                        PlacedAtUtc = DateTimeOffset.UtcNow,
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                    },
                },
            });

            _ = writeContext.WorkspaceMinigameSettings.Add(new WorkspaceMinigameSettings
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            Guid countdownTimerId = Guid.CreateVersion7();
            _ = writeContext.WorkspaceCountdownTimers.Add(new WorkspaceCountdownTimer
            {
                Id = countdownTimerId,
                WorkspaceId = workspaceId,
                Name = "Cascade Countdown",
                TimerSlug = "cascade-countdown",
                InitialDurationSeconds = 600,
                RemainingSecondsAtAnchor = 600,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                PlatformTriggers =
                {
                    new WorkspaceCountdownTimerPlatformTrigger
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        TimerId = countdownTimerId,
                        PlatformId = "twitch",
                        IsEnabled = true,
                        ConfigJson = "{}",
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                    },
                },
                HistoryEntries =
                {
                    new WorkspaceCountdownTimerHistoryEntry
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        TimerId = countdownTimerId,
                        TimestampUtc = DateTimeOffset.UtcNow,
                        Origin = "twitch",
                        EventType = "subscribe",
                        EventDescription = "Cascade sub",
                        AppliedDeltaSeconds = 60,
                    },
                },
            });

            _ = writeContext.WorkspaceObsConnections.Add(new WorkspaceObsConnection
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Host = "127.0.0.1",
                Port = 4455,
                IsEnabled = true,
                AutoReconnect = true,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = writeContext.WorkspaceExternalTriggers.Add(new WorkspaceExternalTrigger
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Cascade External Trigger",
                TriggerSlug = "cascade-external-trigger",
                ActionType = ExternalTriggerActionType.Counter,
                ConfigJson = "{\"action\":\"increment\",\"counterName\":\"deaths\"}",
                IsEnabled = true,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = writeContext.WorkspaceOverlays.Add(new WorkspaceOverlay
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = "Cascade Overlay",
                Slug = "cascade-overlay",
                Width = 1920,
                Height = 1080,
                Revision = 1,
                DefinitionJson = "{}",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = writeContext.WorkspaceOverlayCupStates.Add(new WorkspaceOverlayCupState
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                CupSlug = "cascade-cup",
                TokensJson = "[]",
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = writeContext.WorkspaceAnnouncementQueueStates.Add(new WorkspaceAnnouncementQueueState
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ChannelName = "default",
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = writeContext.WorkspaceAnnouncementQueueItems.Add(new WorkspaceAnnouncementQueueItem
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ChannelName = "default",
                PlatformId = "twitch",
                PlatformChannelId = "ch1",
                EventCategory = "follow",
                Status = AnnouncementItemStatus.Queued,
                OverlayPayloadJson = "{}",
                EnqueuedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = await writeContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (StreamActionsDbContext deleteContext = factory.CreateDbContext())
        {
            Workspace workspace = await deleteContext.Workspaces
                .AsTracking()
                .FirstAsync(x => x.Id == workspaceId, TestContext.Current.CancellationToken);
            _ = deleteContext.Workspaces.Remove(workspace);
            _ = await deleteContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using StreamActionsDbContext verifyContext = factory.CreateDbContext();
        _ = (await verifyContext.CustomCommands.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.PermissionGroups.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.PermissionGrants.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceViewerProfiles.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceViewerIdentities.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceQuotes.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceViewerQueues.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceViewerQueueEntries.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspacePolls.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspacePollOptions.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspacePollVotes.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceRaffles.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceRaffleEntries.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceRaffleWinners.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceSongRequestSettings.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceSongQueueItems.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceSongBackupItems.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceSongBlocklistEntries.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceBettingPools.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceBettingOptions.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceBettingWagers.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceMinigameSettings.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceCountdownTimers.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceCountdownTimerPlatformTriggers.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceCountdownTimerHistoryEntries.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceObsConnections.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceExternalTriggers.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceOverlays.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceOverlayCupStates.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceAnnouncementQueueStates.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _ = (await verifyContext.WorkspaceAnnouncementQueueItems.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    private static StreamActionsDbContext CreateProviderContext(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.Sqlite => new SqliteStreamActionsDbContext(
            new DbContextOptionsBuilder<SqliteStreamActionsDbContext>()
                .UseSqlite("Data Source=:memory:")
                .Options),
        DatabaseProvider.Postgres => new PostgresStreamActionsDbContext(
            new DbContextOptionsBuilder<PostgresStreamActionsDbContext>()
                .UseNpgsql("Host=localhost;Database=streamactions;Username=sa;Password=sa")
                .Options),
        DatabaseProvider.MySql => new MySqlStreamActionsDbContext(
            new DbContextOptionsBuilder<MySqlStreamActionsDbContext>()
                .UseMySql(
                    "Server=localhost;Database=streamactions;Uid=sa;Pwd=sa;",
                    MySqlServerVersion.MySql(new Version(8, 4, 0)))
                .Options),
        DatabaseProvider.MariaDb => new MySqlStreamActionsDbContext(
            new DbContextOptionsBuilder<MySqlStreamActionsDbContext>()
                .UseMySql(
                    "Server=localhost;Database=streamactions;Uid=sa;Pwd=sa;",
                    MySqlServerVersion.MariaDb(new Version(11, 8, 0)))
                .Options),
        DatabaseProvider.SqlServer => new SqlServerStreamActionsDbContext(
            new DbContextOptionsBuilder<SqlServerStreamActionsDbContext>()
                .UseSqlServer("Server=localhost;Database=streamactions;Trusted_Connection=True;")
                .Options),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
    #endregion
}
