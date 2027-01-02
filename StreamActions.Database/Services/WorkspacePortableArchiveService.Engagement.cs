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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using StreamActions.Core.Workspaces;

namespace StreamActions.Database.Services;

public sealed partial class WorkspacePortableArchiveService
{
    /// <summary>
    /// Populates engagement, quotes, loyalty, song requests, minigames, viewers, queues, polls, raffles, betting,
    /// and moderation strike records on <paramref name="manifest"/>.
    /// </summary>
    private static async ValueTask ExportEngagementAndLoyaltyAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive manifest,
        CancellationToken cancellationToken)
    {
        WorkspaceEngagementSettings? engagement = await dbContext.WorkspaceEngagementSettings
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceQuote> quotes = await dbContext.WorkspaceQuotes
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.QuoteNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        WorkspaceLoyaltySettings? loyalty = await dbContext.WorkspaceLoyaltySettings
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceLoyaltyStoreItem> storeItems = await dbContext.WorkspaceLoyaltyStoreItems
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        WorkspaceSongRequestSettings? songSettings = await dbContext.WorkspaceSongRequestSettings
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceSongBackupItem> songBackupItems = await dbContext.WorkspaceSongBackupItems
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.SortOrder)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceSongBlocklistEntry> songBlocklist = await dbContext.WorkspaceSongBlocklistEntries
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.TargetId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        WorkspaceMinigameSettings? minigameSettings = await dbContext.WorkspaceMinigameSettings
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceViewerProfile> viewerProfiles = await dbContext.WorkspaceViewerProfiles
            .Include(static x => x.Identities)
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceViewerIdentity> viewerIdentities = await dbContext.WorkspaceViewerIdentities
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PlatformId)
            .ThenBy(static x => x.PlatformUserId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceViewerQueue> queues = await dbContext.WorkspaceViewerQueues
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceViewerQueueEntry> queueEntries = await dbContext.WorkspaceViewerQueueEntries
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Position)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspacePoll> polls = await dbContext.WorkspacePolls
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspacePollOption> pollOptions = await dbContext.WorkspacePollOptions
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.OptionNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspacePollVote> pollVotes = [.. (await dbContext.WorkspacePollVotes
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .OrderBy(static x => x.VotedAtUtc)];

        List<WorkspaceRaffle> raffles = await dbContext.WorkspaceRaffles
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceRaffleEntry> raffleEntries = [.. (await dbContext.WorkspaceRaffleEntries
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .OrderBy(static x => x.EnteredAtUtc)];
        List<WorkspaceRaffleWinner> raffleWinners = await dbContext.WorkspaceRaffleWinners
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.DrawSequence)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceBettingPool> bettingPools = await dbContext.WorkspaceBettingPools
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceBettingOption> bettingOptions = await dbContext.WorkspaceBettingOptions
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.OptionNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<WorkspaceBettingWager> bettingWagers = [.. (await dbContext.WorkspaceBettingWagers
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .OrderBy(static x => x.PlacedAtUtc)];

        List<UserModerationRecord> modRecords = await dbContext.UserModerationRecords
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.PlatformId)
            .ThenBy(static x => x.PlatformUserId)
            .ThenBy(static x => x.FilterCategory)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        manifest.EngagementSettings = engagement is null ? null : new PortableEngagementSettingsDto
        {
            MaxActiveQueues = engagement.MaxActiveQueues,
            MaxActivePolls = engagement.MaxActivePolls,
            MaxActiveRaffles = engagement.MaxActiveRaffles,
            NextQuoteNumber = engagement.NextQuoteNumber,
            UpdatedAtUtc = engagement.UpdatedAtUtc,
        };
        manifest.Quotes = [.. quotes.Select(static q => new PortableQuoteDto
        {
            QuoteNumber = q.QuoteNumber,
            Text = q.Text,
            AuthorDisplayName = q.AuthorDisplayName,
            GameCategory = q.GameCategory,
            CreatedAtUtc = q.CreatedAtUtc,
        })];
        manifest.LoyaltySettings = loyalty is null ? null : new PortableLoyaltySettingsDto
        {
            IsLoyaltyEnabled = loyalty.IsLoyaltyEnabled,
            CurrencySingularName = loyalty.CurrencySingularName,
            CurrencyPluralName = loyalty.CurrencyPluralName,
            OnlineTickIntervalSeconds = loyalty.OnlineTickIntervalSeconds,
            OfflineTickIntervalSeconds = loyalty.OfflineTickIntervalSeconds,
            OnlineBasePayoutPoints = loyalty.OnlineBasePayoutPoints,
            OfflineBasePayoutPoints = loyalty.OfflineBasePayoutPoints,
            Tier1Multiplier = loyalty.Tier1Multiplier,
            Tier2Multiplier = loyalty.Tier2Multiplier,
            Tier3Multiplier = loyalty.Tier3Multiplier,
            SubBaseAwardPoints = loyalty.SubBaseAwardPoints,
            ResubBaseAwardPoints = loyalty.ResubBaseAwardPoints,
            GiftSubGiverPointsPerSub = loyalty.GiftSubGiverPointsPerSub,
            AwardGiftSubRecipientBonus = loyalty.AwardGiftSubRecipientBonus,
            GiftSubRecipientBonusPoints = loyalty.GiftSubRecipientBonusPoints,
            InactivityDecayEnabled = loyalty.InactivityDecayEnabled,
            InactivityDecayDays = loyalty.InactivityDecayDays,
            InactivityDecayMode = loyalty.InactivityDecayMode,
            InactivityDecayValue = loyalty.InactivityDecayValue,
            InactivityDecayFloorPoints = loyalty.InactivityDecayFloorPoints,
            InactivityDecayIntervalHours = loyalty.InactivityDecayIntervalHours,
            IsXpEnabled = loyalty.IsXpEnabled,
            XpPerChatMessage = loyalty.XpPerChatMessage,
            XpChatCooldownSeconds = loyalty.XpChatCooldownSeconds,
            XpBaseRequirement = loyalty.XpBaseRequirement,
            XpGrowthFactor = loyalty.XpGrowthFactor,
            AnnounceLevelUpInChat = loyalty.AnnounceLevelUpInChat,
            RankTiersJson = loyalty.RankTiersJson,
            ViewerIdentityLinkCooldownHours = loyalty.ViewerIdentityLinkCooldownHours,
            AllowPointTransfers = loyalty.AllowPointTransfers,
            AllowPortalPointTransfers = loyalty.AllowPortalPointTransfers,
            MinPointTransferAmount = loyalty.MinPointTransferAmount,
            MaxPointTransferAmount = loyalty.MaxPointTransferAmount,
            PointTransferCooldownSeconds = loyalty.PointTransferCooldownSeconds,
            UpdatedAtUtc = loyalty.UpdatedAtUtc,
        };
        manifest.LoyaltyStoreItems = [.. storeItems.Select(static s => new PortableLoyaltyStoreItemDto
        {
            Slug = s.Slug,
            Title = s.Title,
            Description = s.Description,
            ItemType = s.ItemType,
            CostPoints = s.CostPoints,
            GlobalCooldownSeconds = s.GlobalCooldownSeconds,
            UserCooldownSeconds = s.UserCooldownSeconds,
            MaxRedemptionsPerStream = s.MaxRedemptionsPerStream,
            RoutineJson = s.RoutineJson,
            OriginalActionTaskId = s.ActionTaskId,
            SoundAssetKey = s.SoundAssetKey,
            AlertTemplateText = s.AlertTemplateText,
            CountdownTimerSlug = s.CountdownTimerSlug,
            CountdownTimerIncreaseSeconds = s.CountdownTimerIncreaseSeconds,
            RequireStreamLive = s.RequireStreamLive,
            IsEnabled = s.IsEnabled,
            CreatedAtUtc = s.CreatedAtUtc,
            UpdatedAtUtc = s.UpdatedAtUtc,
        })];
        manifest.SongRequestSettings = songSettings is null ? null : new PortableSongRequestSettingsDto
        {
            IsEnabled = songSettings.IsEnabled,
            MaxDurationSeconds = songSettings.MaxDurationSeconds,
            MinViewCount = songSettings.MinViewCount,
            MinLikeToViewRatio = songSettings.MinLikeToViewRatio,
            RequireEmbeddable = songSettings.RequireEmbeddable,
            BlockLiveStreams = songSettings.BlockLiveStreams,
            BlockAgeRestricted = songSettings.BlockAgeRestricted,
            MaxQueueSize = songSettings.MaxQueueSize,
            MaxRequestsPerViewer = songSettings.MaxRequestsPerViewer,
            RequestCostPoints = songSettings.RequestCostPoints,
            RefundOnWrongSong = songSettings.RefundOnWrongSong,
            AllowPriorityPromotionForSubscribers = songSettings.AllowPriorityPromotionForSubscribers,
            AllowPriorityPromotionForVips = songSettings.AllowPriorityPromotionForVips,
            VoteSkipThreshold = songSettings.VoteSkipThreshold,
            BackupPlaylistEnabled = songSettings.BackupPlaylistEnabled,
            BackupPlaylistShuffle = songSettings.BackupPlaylistShuffle,
            UpdatedAtUtc = songSettings.UpdatedAtUtc,
        };
        manifest.SongBackupItems = [.. songBackupItems.Select(static s => new PortableSongBackupItemDto
        {
            VideoId = s.VideoId,
            Title = s.Title,
            ChannelId = s.ChannelId,
            ChannelTitle = s.ChannelTitle,
            DurationSeconds = s.DurationSeconds,
            SortOrder = s.SortOrder,
            AddedAtUtc = s.AddedAtUtc,
        })];
        manifest.SongBlocklistEntries = [.. songBlocklist.Select(static b => new PortableSongBlocklistEntryDto
        {
            EntryType = b.EntryType,
            TargetId = b.TargetId,
            Reason = b.Reason,
            CreatedAtUtc = b.CreatedAtUtc,
        })];
        manifest.MinigameSettings = minigameSettings is null ? null : new PortableMinigameSettingsDto
        {
            IsEnabled = minigameSettings.IsEnabled,
            RollCooldownSeconds = minigameSettings.RollCooldownSeconds,
            RollCostPoints = minigameSettings.RollCostPoints,
            RollMaxSides = minigameSettings.RollMaxSides,
            RollDoublesBonusPoints = minigameSettings.RollDoublesBonusPoints,
            SlotCooldownSeconds = minigameSettings.SlotCooldownSeconds,
            SlotCostPoints = minigameSettings.SlotCostPoints,
            SlotJackpotMultiplier = minigameSettings.SlotJackpotMultiplier,
            SlotPairMultiplier = minigameSettings.SlotPairMultiplier,
            RouletteCooldownSeconds = minigameSettings.RouletteCooldownSeconds,
            RouletteChambers = minigameSettings.RouletteChambers,
            RouletteSurvivalRewardPoints = minigameSettings.RouletteSurvivalRewardPoints,
            EightBallCooldownSeconds = minigameSettings.EightBallCooldownSeconds,
            AdventureJoinWindowSeconds = minigameSettings.AdventureJoinWindowSeconds,
            AdventureCooldownSeconds = minigameSettings.AdventureCooldownSeconds,
            AdventureMinBetPoints = minigameSettings.AdventureMinBetPoints,
            AdventureMaxBetPoints = minigameSettings.AdventureMaxBetPoints,
            AdventureWinChancePercent = minigameSettings.AdventureWinChancePercent,
            AdventurePayoutMultiplier = minigameSettings.AdventurePayoutMultiplier,
            UpdatedAtUtc = minigameSettings.UpdatedAtUtc,
        };
        manifest.ViewerProfiles =
        [
            .. viewerProfiles.Select(static v =>
            {
                WorkspaceViewerIdentity? primary = v.Identities.FirstOrDefault(static i => i.IsPrimary)
                    ?? v.Identities.OrderBy(static i => i.LinkedAtUtc).FirstOrDefault();

                return new PortableViewerProfileDto
                {
                    OriginalProfileId = v.Id,
                    PlatformId = primary?.PlatformId ?? string.Empty,
                    PlatformUserId = primary?.PlatformUserId ?? string.Empty,
                    LastKnownLogin = v.LastKnownLogin,
                    LastKnownDisplayName = v.LastKnownDisplayName,
                    Points = v.Points,
                    WatchTimeSeconds = v.WatchTimeSeconds,
                    ChatXp = v.ChatXp,
                    HasEverFollowed = v.HasEverFollowed,
                    FirstFollowedAtUtc = v.FirstFollowedAtUtc,
                    LastActivityAtUtc = v.LastActivityAtUtc,
                    LastIdentityUnlinkedAtUtc = v.LastIdentityUnlinkedAtUtc,
                    UpdatedAtUtc = v.UpdatedAtUtc,
                };
            }),
        ];
        manifest.ViewerIdentities =
        [
            .. viewerIdentities.Select(static i => new PortableViewerIdentityDto
            {
                OriginalProfileId = i.ViewerProfileId,
                PlatformId = i.PlatformId,
                PlatformUserId = i.PlatformUserId,
                NormalizedLogin = i.NormalizedLogin,
                DisplayName = i.DisplayName,
                IsPrimary = i.IsPrimary,
                LinkedAtUtc = i.LinkedAtUtc,
                LastUnlinkedAtUtc = i.LastUnlinkedAtUtc,
            }),
        ];
        manifest.ViewerQueues = [.. queues.Select(static q => new PortableViewerQueueDto
        {
            OriginalQueueId = q.Id,
            Title = q.Title,
            Slug = q.Slug,
            IsPrimary = q.IsPrimary,
            Status = q.Status,
            EligibilityRulesJson = q.EligibilityRulesJson,
            MaxSize = q.MaxSize,
            EntryCostPoints = q.EntryCostPoints,
            RefundOnLeave = q.RefundOnLeave,
            RefundOnCancel = q.RefundOnCancel,
            BoundGameCategory = q.BoundGameCategory,
            NormalizedBoundGameCategory = q.NormalizedBoundGameCategory,
            BoundPlatformCategoryId = q.BoundPlatformCategoryId,
            AutoActivateOnCategoryMatch = q.AutoActivateOnCategoryMatch,
            PromoteToPrimaryOnAutoActivate = q.PromoteToPrimaryOnAutoActivate,
            AutoCloseDurationSeconds = q.AutoCloseDurationSeconds,
            ClosesAtUtc = q.ClosesAtUtc,
            PausedRemainingSeconds = q.PausedRemainingSeconds,
            WarningBeforeCloseSeconds = q.WarningBeforeCloseSeconds,
            CloseWarningSentAtUtc = q.CloseWarningSentAtUtc,
            AnnounceOnAutoClose = q.AnnounceOnAutoClose,
            CreatedAtUtc = q.CreatedAtUtc,
            UpdatedAtUtc = q.UpdatedAtUtc,
            ClosedAtUtc = q.ClosedAtUtc,
        })];
        manifest.ViewerQueueEntries = [.. queueEntries.Select(static e => new PortableViewerQueueEntryDto
        {
            OriginalQueueId = e.QueueId,
            OriginalViewerProfileId = e.ViewerProfileId,
            PlatformId = e.PlatformId,
            PlatformUserId = e.PlatformUserId,
            DisplayName = e.DisplayName,
            Note = e.Note,
            Status = e.Status,
            Position = e.Position,
            PointsPaid = e.PointsPaid,
            PointsRefunded = e.PointsRefunded,
            JoinedAtUtc = e.JoinedAtUtc,
            PickedAtUtc = e.PickedAtUtc,
            UpdatedAtUtc = e.UpdatedAtUtc,
        })];
        manifest.Polls = [.. polls.Select(static p => new PortablePollDto
        {
            OriginalPollId = p.Id,
            Title = p.Title,
            Slug = p.Slug,
            IsPrimary = p.IsPrimary,
            Status = p.Status,
            EligibilityRulesJson = p.EligibilityRulesJson,
            AllowVoteChange = p.AllowVoteChange,
            RequireCommandToVote = p.RequireCommandToVote,
            CustomVotingCommand = p.CustomVotingCommand,
            MaxChoices = p.MaxChoices,
            AllowOptionTextVoting = p.AllowOptionTextVoting,
            AutoCloseDurationSeconds = p.AutoCloseDurationSeconds,
            ClosesAtUtc = p.ClosesAtUtc,
            PausedRemainingSeconds = p.PausedRemainingSeconds,
            WarningBeforeCloseSeconds = p.WarningBeforeCloseSeconds,
            CloseWarningSentAtUtc = p.CloseWarningSentAtUtc,
            AnnounceOnAutoClose = p.AnnounceOnAutoClose,
            ResultsVisibility = p.ResultsVisibility,
            DisplayType = p.DisplayType,
            ShowVoteCount = p.ShowVoteCount,
            ShowVotePercent = p.ShowVotePercent,
            CreatedAtUtc = p.CreatedAtUtc,
            UpdatedAtUtc = p.UpdatedAtUtc,
            ClosedAtUtc = p.ClosedAtUtc,
        })];
        manifest.PollOptions = [.. pollOptions.Select(static o => new PortablePollOptionDto
        {
            OriginalOptionId = o.Id,
            OriginalPollId = o.PollId,
            OptionNumber = o.OptionNumber,
            Label = o.Label,
            NormalizedLabel = o.NormalizedLabel,
        })];
        manifest.PollVotes = [.. pollVotes.Select(static v => new PortablePollVoteDto
        {
            OriginalPollId = v.PollId,
            OriginalOptionId = v.OptionId,
            OriginalViewerProfileId = v.ViewerProfileId,
            PlatformId = v.PlatformId,
            PlatformUserId = v.PlatformUserId,
            DisplayName = v.DisplayName,
            VotedAtUtc = v.VotedAtUtc,
            UpdatedAtUtc = v.UpdatedAtUtc,
        })];
        manifest.Raffles = [.. raffles.Select(static r => new PortableRaffleDto
        {
            OriginalRaffleId = r.Id,
            Title = r.Title,
            Slug = r.Slug,
            IsPrimary = r.IsPrimary,
            Status = r.Status,
            Keyword = r.Keyword,
            EligibilityRulesJson = r.EligibilityRulesJson,
            EntryCostPoints = r.EntryCostPoints,
            MaxEntriesPerViewer = r.MaxEntriesPerViewer,
            MaxTotalTicketsPerViewer = r.MaxTotalTicketsPerViewer,
            RefundOnCancelBeforeDraw = r.RefundOnCancelBeforeDraw,
            WeightStackingMode = r.WeightStackingMode,
            WeightRulesJson = r.WeightRulesJson,
            RemoveWinnerOnRedraw = r.RemoveWinnerOnRedraw,
            RepeatWinnerCooldownHours = r.RepeatWinnerCooldownHours,
            RepeatWinnerCooldownRaffles = r.RepeatWinnerCooldownRaffles,
            AllowRepeatWinnersOverride = r.AllowRepeatWinnersOverride,
            WinnerClaimTimeoutSeconds = r.WinnerClaimTimeoutSeconds,
            AutoCloseDurationSeconds = r.AutoCloseDurationSeconds,
            ClosesAtUtc = r.ClosesAtUtc,
            PausedRemainingSeconds = r.PausedRemainingSeconds,
            WarningBeforeCloseSeconds = r.WarningBeforeCloseSeconds,
            CloseWarningSentAtUtc = r.CloseWarningSentAtUtc,
            AnnounceOnAutoClose = r.AnnounceOnAutoClose,
            CreatedAtUtc = r.CreatedAtUtc,
            UpdatedAtUtc = r.UpdatedAtUtc,
            ClosedAtUtc = r.ClosedAtUtc,
        })];
        manifest.RaffleEntries = [.. raffleEntries.Select(static e => new PortableRaffleEntryDto
        {
            OriginalRaffleId = e.RaffleId,
            OriginalViewerProfileId = e.ViewerProfileId,
            PlatformId = e.PlatformId,
            PlatformUserId = e.PlatformUserId,
            DisplayName = e.DisplayName,
            PurchasedEntries = e.PurchasedEntries,
            BonusEntries = e.BonusEntries,
            EffectiveTickets = e.EffectiveTickets,
            PointsPaid = e.PointsPaid,
            PointsRefunded = e.PointsRefunded,
            IsRemovedFromPool = e.IsRemovedFromPool,
            EnteredAtUtc = e.EnteredAtUtc,
            UpdatedAtUtc = e.UpdatedAtUtc,
        })];
        manifest.RaffleWinners = [.. raffleWinners.Select(static w => new PortableRaffleWinnerDto
        {
            OriginalRaffleId = w.RaffleId,
            OriginalViewerProfileId = w.ViewerProfileId,
            PlatformId = w.PlatformId,
            PlatformUserId = w.PlatformUserId,
            DisplayName = w.DisplayName,
            DrawSequence = w.DrawSequence,
            IsReroll = w.IsReroll,
            ClaimDeadlineUtc = w.ClaimDeadlineUtc,
            ClaimedAtUtc = w.ClaimedAtUtc,
            ClaimedPlatformId = w.ClaimedPlatformId,
            ClaimedMessage = w.ClaimedMessage,
            DrawnAtUtc = w.DrawnAtUtc,
        })];
        manifest.BettingPools = [.. bettingPools.Select(static p => new PortableBettingPoolDto
        {
            OriginalPoolId = p.Id,
            Title = p.Title,
            Slug = p.Slug,
            Status = p.Status,
            PayoutMode = p.PayoutMode,
            MinBetPoints = p.MinBetPoints,
            MaxBetPoints = p.MaxBetPoints,
            LockDurationSeconds = p.LockDurationSeconds,
            LocksAtUtc = p.LocksAtUtc,
            OriginalWinningOptionId = p.WinningOptionId,
            CreatedAtUtc = p.CreatedAtUtc,
            UpdatedAtUtc = p.UpdatedAtUtc,
            LockedAtUtc = p.LockedAtUtc,
            ResolvedAtUtc = p.ResolvedAtUtc,
        })];
        manifest.BettingOptions = [.. bettingOptions.Select(static o => new PortableBettingOptionDto
        {
            OriginalOptionId = o.Id,
            OriginalPoolId = o.PoolId,
            OptionNumber = o.OptionNumber,
            Label = o.Label,
            NormalizedLabel = o.NormalizedLabel,
            FixedOddsMultiplier = o.FixedOddsMultiplier,
        })];
        manifest.BettingWagers = [.. bettingWagers.Select(static w => new PortableBettingWagerDto
        {
            OriginalPoolId = w.PoolId,
            OriginalOptionId = w.OptionId,
            OriginalViewerProfileId = w.ViewerProfileId,
            PlatformId = w.PlatformId,
            PlatformUserId = w.PlatformUserId,
            DisplayName = w.DisplayName,
            AmountPoints = w.AmountPoints,
            PayoutPoints = w.PayoutPoints,
            IsRefunded = w.IsRefunded,
            PlacedAtUtc = w.PlacedAtUtc,
            UpdatedAtUtc = w.UpdatedAtUtc,
        })];
        manifest.UserModerationRecords = [.. modRecords.Select(static r => new PortableUserModerationRecordDto
        {
            PlatformId = r.PlatformId,
            PlatformUserId = r.PlatformUserId,
            Username = r.Username,
            FilterCategory = r.FilterCategory,
            StrikeCount = r.StrikeCount,
            LastOffenseAtUtc = r.LastOffenseAtUtc,
            LastActionType = r.LastActionType,
            OriginalLastMatchedRuleId = r.LastMatchedRuleId,
            UpdatedAtUtc = r.UpdatedAtUtc,
        })];
    }

    /// <summary>
    /// Imports engagement, loyalty, song requests, minigames, viewer profiles/identities, queues, polls, raffles,
    /// betting pools (with two-pass <c>WinningOptionId</c> remap), and moderation strike records.
    /// </summary>
    private static async ValueTask ImportEngagementAndLoyaltyAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> taskIdMap,
        Dictionary<Guid, Guid> filterRuleIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.EngagementSettings is not null)
        {
            WorkspaceEngagementSettings? existing = await dbContext.WorkspaceEngagementSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            PortableEngagementSettingsDto dto = archive.EngagementSettings;
            if (existing is null)
            {
                _ = dbContext.WorkspaceEngagementSettings.Add(new WorkspaceEngagementSettings
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    MaxActiveQueues = dto.MaxActiveQueues,
                    MaxActivePolls = dto.MaxActivePolls,
                    MaxActiveRaffles = dto.MaxActiveRaffles,
                    NextQuoteNumber = dto.NextQuoteNumber,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("engagementSettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existing.MaxActiveQueues = dto.MaxActiveQueues;
                existing.MaxActivePolls = dto.MaxActivePolls;
                existing.MaxActiveRaffles = dto.MaxActiveRaffles;
                existing.NextQuoteNumber = dto.NextQuoteNumber;
                existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("engagementSettings");
            }
            else
            {
                counts.Skipped("engagementSettings");
            }
        }

        if (archive.Quotes.Count > 0)
        {
            Dictionary<int, WorkspaceQuote> existingQuotes = (await dbContext.WorkspaceQuotes
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static q => q.QuoteNumber);

            foreach (PortableQuoteDto dto in archive.Quotes)
            {
                if (existingQuotes.TryGetValue(dto.QuoteNumber, out WorkspaceQuote? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Text = dto.Text;
                        existing.AuthorDisplayName = dto.AuthorDisplayName;
                        existing.GameCategory = dto.GameCategory;
                        counts.Updated("quotes");
                    }
                    else
                    {
                        counts.Skipped("quotes");
                    }

                    continue;
                }

                WorkspaceQuote created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    QuoteNumber = dto.QuoteNumber,
                    Text = dto.Text,
                    AuthorDisplayName = dto.AuthorDisplayName,
                    GameCategory = dto.GameCategory,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                };
                _ = dbContext.WorkspaceQuotes.Add(created);
                existingQuotes[dto.QuoteNumber] = created;
                counts.Imported("quotes");
            }
        }

        if (archive.LoyaltySettings is not null)
        {
            WorkspaceLoyaltySettings? existing = await dbContext.WorkspaceLoyaltySettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            PortableLoyaltySettingsDto dto = archive.LoyaltySettings;
            if (existing is null)
            {
                _ = dbContext.WorkspaceLoyaltySettings.Add(new WorkspaceLoyaltySettings
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    IsLoyaltyEnabled = dto.IsLoyaltyEnabled,
                    CurrencySingularName = dto.CurrencySingularName,
                    CurrencyPluralName = dto.CurrencyPluralName,
                    OnlineTickIntervalSeconds = dto.OnlineTickIntervalSeconds,
                    OfflineTickIntervalSeconds = dto.OfflineTickIntervalSeconds,
                    OnlineBasePayoutPoints = dto.OnlineBasePayoutPoints,
                    OfflineBasePayoutPoints = dto.OfflineBasePayoutPoints,
                    Tier1Multiplier = dto.Tier1Multiplier,
                    Tier2Multiplier = dto.Tier2Multiplier,
                    Tier3Multiplier = dto.Tier3Multiplier,
                    SubBaseAwardPoints = dto.SubBaseAwardPoints,
                    ResubBaseAwardPoints = dto.ResubBaseAwardPoints,
                    GiftSubGiverPointsPerSub = dto.GiftSubGiverPointsPerSub,
                    AwardGiftSubRecipientBonus = dto.AwardGiftSubRecipientBonus,
                    GiftSubRecipientBonusPoints = dto.GiftSubRecipientBonusPoints,
                    InactivityDecayEnabled = dto.InactivityDecayEnabled,
                    InactivityDecayDays = dto.InactivityDecayDays,
                    InactivityDecayMode = dto.InactivityDecayMode,
                    InactivityDecayValue = dto.InactivityDecayValue,
                    InactivityDecayFloorPoints = dto.InactivityDecayFloorPoints,
                    InactivityDecayIntervalHours = dto.InactivityDecayIntervalHours,
                    IsXpEnabled = dto.IsXpEnabled,
                    XpPerChatMessage = dto.XpPerChatMessage,
                    XpChatCooldownSeconds = dto.XpChatCooldownSeconds,
                    XpBaseRequirement = dto.XpBaseRequirement,
                    XpGrowthFactor = dto.XpGrowthFactor,
                    AnnounceLevelUpInChat = dto.AnnounceLevelUpInChat,
                    RankTiersJson = dto.RankTiersJson,
                    ViewerIdentityLinkCooldownHours = dto.ViewerIdentityLinkCooldownHours,
                    AllowPointTransfers = dto.AllowPointTransfers,
                    AllowPortalPointTransfers = dto.AllowPortalPointTransfers,
                    MinPointTransferAmount = dto.MinPointTransferAmount,
                    MaxPointTransferAmount = dto.MaxPointTransferAmount,
                    PointTransferCooldownSeconds = dto.PointTransferCooldownSeconds,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("loyaltySettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existing.IsLoyaltyEnabled = dto.IsLoyaltyEnabled;
                existing.CurrencySingularName = dto.CurrencySingularName;
                existing.CurrencyPluralName = dto.CurrencyPluralName;
                existing.OnlineTickIntervalSeconds = dto.OnlineTickIntervalSeconds;
                existing.OfflineTickIntervalSeconds = dto.OfflineTickIntervalSeconds;
                existing.OnlineBasePayoutPoints = dto.OnlineBasePayoutPoints;
                existing.OfflineBasePayoutPoints = dto.OfflineBasePayoutPoints;
                existing.Tier1Multiplier = dto.Tier1Multiplier;
                existing.Tier2Multiplier = dto.Tier2Multiplier;
                existing.Tier3Multiplier = dto.Tier3Multiplier;
                existing.SubBaseAwardPoints = dto.SubBaseAwardPoints;
                existing.ResubBaseAwardPoints = dto.ResubBaseAwardPoints;
                existing.GiftSubGiverPointsPerSub = dto.GiftSubGiverPointsPerSub;
                existing.AwardGiftSubRecipientBonus = dto.AwardGiftSubRecipientBonus;
                existing.GiftSubRecipientBonusPoints = dto.GiftSubRecipientBonusPoints;
                existing.InactivityDecayEnabled = dto.InactivityDecayEnabled;
                existing.InactivityDecayDays = dto.InactivityDecayDays;
                existing.InactivityDecayMode = dto.InactivityDecayMode;
                existing.InactivityDecayValue = dto.InactivityDecayValue;
                existing.InactivityDecayFloorPoints = dto.InactivityDecayFloorPoints;
                existing.InactivityDecayIntervalHours = dto.InactivityDecayIntervalHours;
                existing.IsXpEnabled = dto.IsXpEnabled;
                existing.XpPerChatMessage = dto.XpPerChatMessage;
                existing.XpChatCooldownSeconds = dto.XpChatCooldownSeconds;
                existing.XpBaseRequirement = dto.XpBaseRequirement;
                existing.XpGrowthFactor = dto.XpGrowthFactor;
                existing.AnnounceLevelUpInChat = dto.AnnounceLevelUpInChat;
                existing.RankTiersJson = dto.RankTiersJson;
                existing.ViewerIdentityLinkCooldownHours = dto.ViewerIdentityLinkCooldownHours;
                existing.AllowPointTransfers = dto.AllowPointTransfers;
                existing.AllowPortalPointTransfers = dto.AllowPortalPointTransfers;
                existing.MinPointTransferAmount = dto.MinPointTransferAmount;
                existing.MaxPointTransferAmount = dto.MaxPointTransferAmount;
                existing.PointTransferCooldownSeconds = dto.PointTransferCooldownSeconds;
                existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("loyaltySettings");
            }
            else
            {
                counts.Skipped("loyaltySettings");
            }
        }

        if (archive.LoyaltyStoreItems.Count > 0)
        {
            Dictionary<string, WorkspaceLoyaltyStoreItem> existingItems = (await dbContext.WorkspaceLoyaltyStoreItems
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static s => NormalizeLower(s.Slug), StringComparer.Ordinal);

            foreach (PortableLoyaltyStoreItemDto dto in archive.LoyaltyStoreItems)
            {
                string slug = NormalizeLower(dto.Slug);
                Guid? mappedTaskId = dto.OriginalActionTaskId.HasValue
                    && taskIdMap.TryGetValue(dto.OriginalActionTaskId.Value, out Guid tId)
                        ? tId
                        : null;

                if (existingItems.TryGetValue(slug, out WorkspaceLoyaltyStoreItem? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Title = dto.Title;
                        existing.Description = dto.Description;
                        existing.ItemType = dto.ItemType;
                        existing.CostPoints = dto.CostPoints;
                        existing.GlobalCooldownSeconds = dto.GlobalCooldownSeconds;
                        existing.UserCooldownSeconds = dto.UserCooldownSeconds;
                        existing.MaxRedemptionsPerStream = dto.MaxRedemptionsPerStream;
                        existing.RoutineJson = dto.RoutineJson;
                        existing.ActionTaskId = mappedTaskId;
                        existing.SoundAssetKey = dto.SoundAssetKey;
                        existing.AlertTemplateText = dto.AlertTemplateText;
                        existing.CountdownTimerSlug = dto.CountdownTimerSlug;
                        existing.CountdownTimerIncreaseSeconds = dto.CountdownTimerIncreaseSeconds;
                        existing.RequireStreamLive = dto.RequireStreamLive;
                        existing.IsEnabled = dto.IsEnabled;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("loyaltyStoreItems");
                    }
                    else
                    {
                        counts.Skipped("loyaltyStoreItems");
                    }

                    continue;
                }

                WorkspaceLoyaltyStoreItem created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Slug = slug,
                    Title = dto.Title,
                    Description = dto.Description,
                    ItemType = dto.ItemType,
                    CostPoints = dto.CostPoints,
                    GlobalCooldownSeconds = dto.GlobalCooldownSeconds,
                    UserCooldownSeconds = dto.UserCooldownSeconds,
                    MaxRedemptionsPerStream = dto.MaxRedemptionsPerStream,
                    RoutineJson = dto.RoutineJson,
                    ActionTaskId = mappedTaskId,
                    SoundAssetKey = dto.SoundAssetKey,
                    AlertTemplateText = dto.AlertTemplateText,
                    CountdownTimerSlug = dto.CountdownTimerSlug,
                    CountdownTimerIncreaseSeconds = dto.CountdownTimerIncreaseSeconds,
                    RequireStreamLive = dto.RequireStreamLive,
                    IsEnabled = dto.IsEnabled,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceLoyaltyStoreItems.Add(created);
                existingItems[slug] = created;
                counts.Imported("loyaltyStoreItems");
            }
        }

        await ImportSongAndMinigameConfigAsync(dbContext, workspaceId, archive, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        Dictionary<Guid, Guid> profileIdMap = await ImportViewersAsync(
            dbContext, workspaceId, archive.ViewerProfiles, archive.ViewerIdentities, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        await ImportQueuesPollsRafflesBettingAsync(
            dbContext, workspaceId, archive, profileIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);

        if (archive.UserModerationRecords.Count > 0)
        {
            Dictionary<(string, string, ModerationFilterCategory), UserModerationRecord> existingMod = (await dbContext.UserModerationRecords
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static r => (NormalizeLower(r.PlatformId), NormalizeLower(r.PlatformUserId), r.FilterCategory));

            foreach (PortableUserModerationRecordDto dto in archive.UserModerationRecords)
            {
                string platformId = NormalizeLower(dto.PlatformId);
                string platformUserId = NormalizeLower(dto.PlatformUserId);
                Guid? mappedRuleId = dto.OriginalLastMatchedRuleId.HasValue
                    && filterRuleIdMap.TryGetValue(dto.OriginalLastMatchedRuleId.Value, out Guid rId)
                        ? rId
                        : null;

                (string, string, ModerationFilterCategory) key = (platformId, platformUserId, dto.FilterCategory);
                if (existingMod.TryGetValue(key, out UserModerationRecord? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Username = dto.Username;
                        existing.StrikeCount = dto.StrikeCount;
                        existing.LastOffenseAtUtc = dto.LastOffenseAtUtc;
                        existing.LastActionType = dto.LastActionType;
                        existing.LastMatchedRuleId = mappedRuleId;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        counts.Updated("userModerationRecords");
                    }
                    else
                    {
                        counts.Skipped("userModerationRecords");
                    }

                    continue;
                }

                UserModerationRecord created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PlatformId = platformId,
                    PlatformUserId = platformUserId,
                    Username = dto.Username,
                    FilterCategory = dto.FilterCategory,
                    StrikeCount = dto.StrikeCount,
                    LastOffenseAtUtc = dto.LastOffenseAtUtc,
                    LastActionType = dto.LastActionType,
                    LastMatchedRuleId = mappedRuleId,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.UserModerationRecords.Add(created);
                existingMod[key] = created;
                counts.Imported("userModerationRecords");
            }
        }
    }

    /// <summary>
    /// Imports song request settings, backup playlist items, blocklist entries, and minigame settings.
    /// </summary>
    private static async ValueTask ImportSongAndMinigameConfigAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.SongRequestSettings is not null)
        {
            WorkspaceSongRequestSettings? existing = await dbContext.WorkspaceSongRequestSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            PortableSongRequestSettingsDto dto = archive.SongRequestSettings;
            if (existing is null)
            {
                _ = dbContext.WorkspaceSongRequestSettings.Add(new WorkspaceSongRequestSettings
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    IsEnabled = dto.IsEnabled,
                    MaxDurationSeconds = dto.MaxDurationSeconds,
                    MinViewCount = dto.MinViewCount,
                    MinLikeToViewRatio = dto.MinLikeToViewRatio,
                    RequireEmbeddable = dto.RequireEmbeddable,
                    BlockLiveStreams = dto.BlockLiveStreams,
                    BlockAgeRestricted = dto.BlockAgeRestricted,
                    MaxQueueSize = dto.MaxQueueSize,
                    MaxRequestsPerViewer = dto.MaxRequestsPerViewer,
                    RequestCostPoints = dto.RequestCostPoints,
                    RefundOnWrongSong = dto.RefundOnWrongSong,
                    AllowPriorityPromotionForSubscribers = dto.AllowPriorityPromotionForSubscribers,
                    AllowPriorityPromotionForVips = dto.AllowPriorityPromotionForVips,
                    VoteSkipThreshold = dto.VoteSkipThreshold,
                    BackupPlaylistEnabled = dto.BackupPlaylistEnabled,
                    BackupPlaylistShuffle = dto.BackupPlaylistShuffle,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("songRequestSettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existing.IsEnabled = dto.IsEnabled;
                existing.MaxDurationSeconds = dto.MaxDurationSeconds;
                existing.MinViewCount = dto.MinViewCount;
                existing.MinLikeToViewRatio = dto.MinLikeToViewRatio;
                existing.RequireEmbeddable = dto.RequireEmbeddable;
                existing.BlockLiveStreams = dto.BlockLiveStreams;
                existing.BlockAgeRestricted = dto.BlockAgeRestricted;
                existing.MaxQueueSize = dto.MaxQueueSize;
                existing.MaxRequestsPerViewer = dto.MaxRequestsPerViewer;
                existing.RequestCostPoints = dto.RequestCostPoints;
                existing.RefundOnWrongSong = dto.RefundOnWrongSong;
                existing.AllowPriorityPromotionForSubscribers = dto.AllowPriorityPromotionForSubscribers;
                existing.AllowPriorityPromotionForVips = dto.AllowPriorityPromotionForVips;
                existing.VoteSkipThreshold = dto.VoteSkipThreshold;
                existing.BackupPlaylistEnabled = dto.BackupPlaylistEnabled;
                existing.BackupPlaylistShuffle = dto.BackupPlaylistShuffle;
                existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("songRequestSettings");
            }
            else
            {
                counts.Skipped("songRequestSettings");
            }
        }

        if (archive.SongBackupItems.Count > 0)
        {
            Dictionary<string, WorkspaceSongBackupItem> existingItems = (await dbContext.WorkspaceSongBackupItems
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static s => s.VideoId, StringComparer.Ordinal);

            foreach (PortableSongBackupItemDto dto in archive.SongBackupItems)
            {
                if (existingItems.TryGetValue(dto.VideoId, out WorkspaceSongBackupItem? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Title = dto.Title;
                        existing.ChannelId = dto.ChannelId;
                        existing.ChannelTitle = dto.ChannelTitle;
                        existing.DurationSeconds = dto.DurationSeconds;
                        existing.SortOrder = dto.SortOrder;
                        counts.Updated("songBackupItems");
                    }
                    else
                    {
                        counts.Skipped("songBackupItems");
                    }

                    continue;
                }

                WorkspaceSongBackupItem created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    VideoId = dto.VideoId,
                    Title = dto.Title,
                    ChannelId = dto.ChannelId,
                    ChannelTitle = dto.ChannelTitle,
                    DurationSeconds = dto.DurationSeconds,
                    SortOrder = dto.SortOrder,
                    AddedAtUtc = dto.AddedAtUtc == default ? now : dto.AddedAtUtc,
                };
                _ = dbContext.WorkspaceSongBackupItems.Add(created);
                existingItems[dto.VideoId] = created;
                counts.Imported("songBackupItems");
            }
        }

        if (archive.SongBlocklistEntries.Count > 0)
        {
            Dictionary<(Core.SongRequests.SongBlocklistEntryType, string), WorkspaceSongBlocklistEntry> existingEntries = (await dbContext.WorkspaceSongBlocklistEntries
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static b => (b.EntryType, b.TargetId));

            foreach (PortableSongBlocklistEntryDto dto in archive.SongBlocklistEntries)
            {
                (Core.SongRequests.SongBlocklistEntryType, string) key = (dto.EntryType, dto.TargetId);
                if (existingEntries.TryGetValue(key, out WorkspaceSongBlocklistEntry? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Reason = dto.Reason;
                        counts.Updated("songBlocklistEntries");
                    }
                    else
                    {
                        counts.Skipped("songBlocklistEntries");
                    }

                    continue;
                }

                WorkspaceSongBlocklistEntry created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    EntryType = dto.EntryType,
                    TargetId = dto.TargetId,
                    Reason = dto.Reason,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                };
                _ = dbContext.WorkspaceSongBlocklistEntries.Add(created);
                existingEntries[key] = created;
                counts.Imported("songBlocklistEntries");
            }
        }

        if (archive.MinigameSettings is not null)
        {
            WorkspaceMinigameSettings? existing = await dbContext.WorkspaceMinigameSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);
            PortableMinigameSettingsDto dto = archive.MinigameSettings;
            if (existing is null)
            {
                _ = dbContext.WorkspaceMinigameSettings.Add(new WorkspaceMinigameSettings
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    IsEnabled = dto.IsEnabled,
                    RollCooldownSeconds = dto.RollCooldownSeconds,
                    RollCostPoints = dto.RollCostPoints,
                    RollMaxSides = dto.RollMaxSides,
                    RollDoublesBonusPoints = dto.RollDoublesBonusPoints,
                    SlotCooldownSeconds = dto.SlotCooldownSeconds,
                    SlotCostPoints = dto.SlotCostPoints,
                    SlotJackpotMultiplier = dto.SlotJackpotMultiplier,
                    SlotPairMultiplier = dto.SlotPairMultiplier,
                    RouletteCooldownSeconds = dto.RouletteCooldownSeconds,
                    RouletteChambers = dto.RouletteChambers,
                    RouletteSurvivalRewardPoints = dto.RouletteSurvivalRewardPoints,
                    EightBallCooldownSeconds = dto.EightBallCooldownSeconds,
                    AdventureJoinWindowSeconds = dto.AdventureJoinWindowSeconds,
                    AdventureCooldownSeconds = dto.AdventureCooldownSeconds,
                    AdventureMinBetPoints = dto.AdventureMinBetPoints,
                    AdventureMaxBetPoints = dto.AdventureMaxBetPoints,
                    AdventureWinChancePercent = dto.AdventureWinChancePercent,
                    AdventurePayoutMultiplier = dto.AdventurePayoutMultiplier,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                });
                counts.Imported("minigameSettings");
            }
            else if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
            {
                existing.IsEnabled = dto.IsEnabled;
                existing.RollCooldownSeconds = dto.RollCooldownSeconds;
                existing.RollCostPoints = dto.RollCostPoints;
                existing.RollMaxSides = dto.RollMaxSides;
                existing.RollDoublesBonusPoints = dto.RollDoublesBonusPoints;
                existing.SlotCooldownSeconds = dto.SlotCooldownSeconds;
                existing.SlotCostPoints = dto.SlotCostPoints;
                existing.SlotJackpotMultiplier = dto.SlotJackpotMultiplier;
                existing.SlotPairMultiplier = dto.SlotPairMultiplier;
                existing.RouletteCooldownSeconds = dto.RouletteCooldownSeconds;
                existing.RouletteChambers = dto.RouletteChambers;
                existing.RouletteSurvivalRewardPoints = dto.RouletteSurvivalRewardPoints;
                existing.EightBallCooldownSeconds = dto.EightBallCooldownSeconds;
                existing.AdventureJoinWindowSeconds = dto.AdventureJoinWindowSeconds;
                existing.AdventureCooldownSeconds = dto.AdventureCooldownSeconds;
                existing.AdventureMinBetPoints = dto.AdventureMinBetPoints;
                existing.AdventureMaxBetPoints = dto.AdventureMaxBetPoints;
                existing.AdventureWinChancePercent = dto.AdventureWinChancePercent;
                existing.AdventurePayoutMultiplier = dto.AdventurePayoutMultiplier;
                existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                counts.Updated("minigameSettings");
            }
            else
            {
                counts.Skipped("minigameSettings");
            }
        }
    }

    /// <summary>
    /// Imports canonical viewer profiles and linked platform identities, resolving existing profiles by identity natural keys.
    /// </summary>
    private static async ValueTask<Dictionary<Guid, Guid>> ImportViewersAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        IReadOnlyList<PortableViewerProfileDto> profileDtos,
        IReadOnlyList<PortableViewerIdentityDto> identityDtos,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, Guid> profileIdMap = [];
        if (profileDtos.Count == 0)
        {
            return profileIdMap;
        }

        Dictionary<Guid, WorkspaceViewerProfile> existingProfilesById = (await dbContext.WorkspaceViewerProfiles
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static p => p.Id);

        Dictionary<(string, string), WorkspaceViewerIdentity> existingIdentities = (await dbContext.WorkspaceViewerIdentities
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToDictionary(static i => (NormalizeLower(i.PlatformId), NormalizeLower(i.PlatformUserId)));

        bool hasExplicitIdentities = identityDtos.Count > 0;
        Dictionary<Guid, List<PortableViewerIdentityDto>> identitiesByOriginalProfile = identityDtos
            .GroupBy(static i => i.OriginalProfileId)
            .ToDictionary(static g => g.Key, static g => g.ToList());

        foreach (PortableViewerProfileDto dto in profileDtos)
        {
            WorkspaceViewerProfile? matchedProfile = null;
            if (hasExplicitIdentities && identitiesByOriginalProfile.TryGetValue(dto.OriginalProfileId, out List<PortableViewerIdentityDto>? linked))
            {
                foreach (PortableViewerIdentityDto candidateIdentity in linked)
                {
                    (string, string) idKey = (NormalizeLower(candidateIdentity.PlatformId), NormalizeLower(candidateIdentity.PlatformUserId));
                    if (existingIdentities.TryGetValue(idKey, out WorkspaceViewerIdentity? existingId)
                        && existingProfilesById.TryGetValue(existingId.ViewerProfileId, out WorkspaceViewerProfile? found))
                    {
                        matchedProfile = found;
                        break;
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(dto.PlatformId) && !string.IsNullOrWhiteSpace(dto.PlatformUserId))
            {
                (string, string) legacyKey = (NormalizeLower(dto.PlatformId), NormalizeLower(dto.PlatformUserId));
                if (existingIdentities.TryGetValue(legacyKey, out WorkspaceViewerIdentity? existingId)
                    && existingProfilesById.TryGetValue(existingId.ViewerProfileId, out WorkspaceViewerProfile? found))
                {
                    matchedProfile = found;
                }
            }

            if (matchedProfile is not null)
            {
                if (dto.OriginalProfileId != Guid.Empty)
                {
                    profileIdMap[dto.OriginalProfileId] = matchedProfile.Id;
                }

                if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                {
                    matchedProfile.LastKnownLogin = dto.LastKnownLogin ?? string.Empty;
                    matchedProfile.LastKnownDisplayName = dto.LastKnownDisplayName ?? string.Empty;
                    matchedProfile.Points = dto.Points;
                    matchedProfile.WatchTimeSeconds = dto.WatchTimeSeconds;
                    matchedProfile.ChatXp = dto.ChatXp;
                    matchedProfile.HasEverFollowed = dto.HasEverFollowed;
                    matchedProfile.FirstFollowedAtUtc = dto.FirstFollowedAtUtc;
                    matchedProfile.LastActivityAtUtc = dto.LastActivityAtUtc;
                    matchedProfile.LastIdentityUnlinkedAtUtc = dto.LastIdentityUnlinkedAtUtc;
                    matchedProfile.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                    counts.Updated("viewerProfiles");
                }
                else
                {
                    counts.Skipped("viewerProfiles");
                }
            }
            else
            {
                Guid newProfileId = Guid.CreateVersion7();
                WorkspaceViewerProfile created = new()
                {
                    Id = newProfileId,
                    WorkspaceId = workspaceId,
                    LastKnownLogin = dto.LastKnownLogin ?? string.Empty,
                    LastKnownDisplayName = dto.LastKnownDisplayName ?? string.Empty,
                    Points = dto.Points,
                    WatchTimeSeconds = dto.WatchTimeSeconds,
                    ChatXp = dto.ChatXp,
                    HasEverFollowed = dto.HasEverFollowed,
                    FirstFollowedAtUtc = dto.FirstFollowedAtUtc,
                    LastActivityAtUtc = dto.LastActivityAtUtc,
                    LastIdentityUnlinkedAtUtc = dto.LastIdentityUnlinkedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                };
                _ = dbContext.WorkspaceViewerProfiles.Add(created);
                existingProfilesById[newProfileId] = created;
                if (dto.OriginalProfileId != Guid.Empty)
                {
                    profileIdMap[dto.OriginalProfileId] = newProfileId;
                }

                counts.Imported("viewerProfiles");
                matchedProfile = created;
            }

            if (!hasExplicitIdentities
                && !string.IsNullOrWhiteSpace(dto.PlatformId)
                && !string.IsNullOrWhiteSpace(dto.PlatformUserId))
            {
                string platformId = NormalizeLower(dto.PlatformId);
                string platformUserId = NormalizeLower(dto.PlatformUserId);
                (string, string) legacyKey = (platformId, platformUserId);
                if (!existingIdentities.ContainsKey(legacyKey))
                {
                    WorkspaceViewerIdentity synthesized = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = matchedProfile.Id,
                        PlatformId = platformId,
                        PlatformUserId = platformUserId,
                        NormalizedLogin = NormalizeLower(dto.LastKnownLogin),
                        DisplayName = (dto.LastKnownDisplayName ?? string.Empty).Trim(),
                        IsPrimary = true,
                        LinkedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    };
                    _ = dbContext.WorkspaceViewerIdentities.Add(synthesized);
                    existingIdentities[legacyKey] = synthesized;
                    counts.Imported("viewerIdentities");
                }
            }
        }

        if (hasExplicitIdentities)
        {
            foreach (PortableViewerIdentityDto dto in identityDtos)
            {
                if (!profileIdMap.TryGetValue(dto.OriginalProfileId, out Guid mappedProfileId))
                {
                    continue;
                }

                string platformId = NormalizeLower(dto.PlatformId);
                string platformUserId = NormalizeLower(dto.PlatformUserId);
                (string, string) key = (platformId, platformUserId);
                if (existingIdentities.TryGetValue(key, out WorkspaceViewerIdentity? existing))
                {
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.NormalizedLogin = NormalizeLower(dto.NormalizedLogin);
                        existing.DisplayName = (dto.DisplayName ?? string.Empty).Trim();
                        existing.IsPrimary = dto.IsPrimary;
                        existing.LastUnlinkedAtUtc = dto.LastUnlinkedAtUtc;
                        counts.Updated("viewerIdentities");
                    }
                    else
                    {
                        counts.Skipped("viewerIdentities");
                    }

                    continue;
                }

                WorkspaceViewerIdentity created = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = mappedProfileId,
                    PlatformId = platformId,
                    PlatformUserId = platformUserId,
                    NormalizedLogin = NormalizeLower(dto.NormalizedLogin),
                    DisplayName = (dto.DisplayName ?? string.Empty).Trim(),
                    IsPrimary = dto.IsPrimary,
                    LinkedAtUtc = dto.LinkedAtUtc == default ? now : dto.LinkedAtUtc,
                    LastUnlinkedAtUtc = dto.LastUnlinkedAtUtc,
                };
                _ = dbContext.WorkspaceViewerIdentities.Add(created);
                existingIdentities[key] = created;
                counts.Imported("viewerIdentities");
            }
        }

        return profileIdMap;
    }

    /// <summary>
    /// Imports viewer queues, polls, raffles, and betting pools (including two-pass <c>WinningOptionId</c> remapping).
    /// </summary>
    private static async ValueTask ImportQueuesPollsRafflesBettingAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> profileIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await ImportViewerQueuesAsync(dbContext, workspaceId, archive, profileIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);
        await ImportPollsAsync(dbContext, workspaceId, archive, profileIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);
        await ImportRafflesAsync(dbContext, workspaceId, archive, profileIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);
        await ImportBettingPoolsAsync(dbContext, workspaceId, archive, profileIdMap, conflictMode, counts, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Imports viewer queues and their entries.
    /// </summary>
    private static async ValueTask ImportViewerQueuesAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> profileIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.ViewerQueues.Count > 0)
        {
            Dictionary<string, WorkspaceViewerQueue> existingQueues = (await dbContext.WorkspaceViewerQueues
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static q => NormalizeLower(q.Slug), StringComparer.Ordinal);
            Dictionary<Guid, Guid> queueIdMap = [];

            foreach (PortableViewerQueueDto dto in archive.ViewerQueues)
            {
                string slug = NormalizeLower(dto.Slug);
                if (existingQueues.TryGetValue(slug, out WorkspaceViewerQueue? existing))
                {
                    queueIdMap[dto.OriginalQueueId] = existing.Id;
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Title = dto.Title;
                        existing.IsPrimary = dto.IsPrimary;
                        existing.Status = dto.Status;
                        existing.EligibilityRulesJson = dto.EligibilityRulesJson;
                        existing.MaxSize = dto.MaxSize;
                        existing.EntryCostPoints = dto.EntryCostPoints;
                        existing.RefundOnLeave = dto.RefundOnLeave;
                        existing.RefundOnCancel = dto.RefundOnCancel;
                        existing.BoundGameCategory = dto.BoundGameCategory;
                        existing.NormalizedBoundGameCategory = dto.NormalizedBoundGameCategory;
                        existing.BoundPlatformCategoryId = dto.BoundPlatformCategoryId;
                        existing.AutoActivateOnCategoryMatch = dto.AutoActivateOnCategoryMatch;
                        existing.PromoteToPrimaryOnAutoActivate = dto.PromoteToPrimaryOnAutoActivate;
                        existing.AutoCloseDurationSeconds = dto.AutoCloseDurationSeconds;
                        existing.ClosesAtUtc = dto.ClosesAtUtc;
                        existing.PausedRemainingSeconds = dto.PausedRemainingSeconds;
                        existing.WarningBeforeCloseSeconds = dto.WarningBeforeCloseSeconds;
                        existing.CloseWarningSentAtUtc = dto.CloseWarningSentAtUtc;
                        existing.AnnounceOnAutoClose = dto.AnnounceOnAutoClose;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        existing.ClosedAtUtc = dto.ClosedAtUtc;
                        counts.Updated("viewerQueues");
                    }
                    else
                    {
                        counts.Skipped("viewerQueues");
                    }

                    continue;
                }

                Guid newId = Guid.CreateVersion7();
                WorkspaceViewerQueue created = new()
                {
                    Id = newId,
                    WorkspaceId = workspaceId,
                    Title = dto.Title,
                    Slug = slug,
                    IsPrimary = dto.IsPrimary,
                    Status = dto.Status,
                    EligibilityRulesJson = dto.EligibilityRulesJson,
                    MaxSize = dto.MaxSize,
                    EntryCostPoints = dto.EntryCostPoints,
                    RefundOnLeave = dto.RefundOnLeave,
                    RefundOnCancel = dto.RefundOnCancel,
                    BoundGameCategory = dto.BoundGameCategory,
                    NormalizedBoundGameCategory = dto.NormalizedBoundGameCategory,
                    BoundPlatformCategoryId = dto.BoundPlatformCategoryId,
                    AutoActivateOnCategoryMatch = dto.AutoActivateOnCategoryMatch,
                    PromoteToPrimaryOnAutoActivate = dto.PromoteToPrimaryOnAutoActivate,
                    AutoCloseDurationSeconds = dto.AutoCloseDurationSeconds,
                    ClosesAtUtc = dto.ClosesAtUtc,
                    PausedRemainingSeconds = dto.PausedRemainingSeconds,
                    WarningBeforeCloseSeconds = dto.WarningBeforeCloseSeconds,
                    CloseWarningSentAtUtc = dto.CloseWarningSentAtUtc,
                    AnnounceOnAutoClose = dto.AnnounceOnAutoClose,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    ClosedAtUtc = dto.ClosedAtUtc,
                };
                _ = dbContext.WorkspaceViewerQueues.Add(created);
                existingQueues[slug] = created;
                queueIdMap[dto.OriginalQueueId] = newId;
                counts.Imported("viewerQueues");
            }

            if (archive.ViewerQueueEntries.Count > 0)
            {
                Dictionary<(Guid, string, string, int), WorkspaceViewerQueueEntry> existingEntries = (await dbContext.WorkspaceViewerQueueEntries
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static e => (e.QueueId, NormalizeLower(e.PlatformId), NormalizeLower(e.PlatformUserId), e.Position));

                foreach (PortableViewerQueueEntryDto dto in archive.ViewerQueueEntries)
                {
                    if (!queueIdMap.TryGetValue(dto.OriginalQueueId, out Guid targetQueueId))
                    {
                        continue;
                    }

                    Guid? mappedProfileId = dto.OriginalViewerProfileId.HasValue
                        && profileIdMap.TryGetValue(dto.OriginalViewerProfileId.Value, out Guid pId)
                            ? pId
                            : null;
                    string platformId = NormalizeLower(dto.PlatformId);
                    string platformUserId = NormalizeLower(dto.PlatformUserId);
                    (Guid, string, string, int) key = (targetQueueId, platformId, platformUserId, dto.Position);
                    if (existingEntries.TryGetValue(key, out WorkspaceViewerQueueEntry? existing))
                    {
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.ViewerProfileId = mappedProfileId;
                            existing.DisplayName = dto.DisplayName;
                            existing.Note = dto.Note;
                            existing.Status = dto.Status;
                            existing.PointsPaid = dto.PointsPaid;
                            existing.PointsRefunded = dto.PointsRefunded;
                            existing.PickedAtUtc = dto.PickedAtUtc;
                            existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                            counts.Updated("viewerQueueEntries");
                        }
                        else
                        {
                            counts.Skipped("viewerQueueEntries");
                        }

                        continue;
                    }

                    WorkspaceViewerQueueEntry created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        QueueId = targetQueueId,
                        ViewerProfileId = mappedProfileId,
                        PlatformId = platformId,
                        PlatformUserId = platformUserId,
                        DisplayName = dto.DisplayName,
                        Note = dto.Note,
                        Status = dto.Status,
                        Position = dto.Position,
                        PointsPaid = dto.PointsPaid,
                        PointsRefunded = dto.PointsRefunded,
                        JoinedAtUtc = dto.JoinedAtUtc == default ? now : dto.JoinedAtUtc,
                        PickedAtUtc = dto.PickedAtUtc,
                        UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    };
                    _ = dbContext.WorkspaceViewerQueueEntries.Add(created);
                    existingEntries[key] = created;
                    counts.Imported("viewerQueueEntries");
                }
            }
        }
    }

    /// <summary>
    /// Imports polls, options, and votes.
    /// </summary>
    private static async ValueTask ImportPollsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> profileIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.Polls.Count > 0)
        {
            Dictionary<string, WorkspacePoll> existingPolls = (await dbContext.WorkspacePolls
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static p => NormalizeLower(p.Slug), StringComparer.Ordinal);
            Dictionary<Guid, Guid> pollIdMap = [];

            foreach (PortablePollDto dto in archive.Polls)
            {
                string slug = NormalizeLower(dto.Slug);
                if (existingPolls.TryGetValue(slug, out WorkspacePoll? existing))
                {
                    pollIdMap[dto.OriginalPollId] = existing.Id;
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Title = dto.Title;
                        existing.IsPrimary = dto.IsPrimary;
                        existing.Status = dto.Status;
                        existing.EligibilityRulesJson = dto.EligibilityRulesJson;
                        existing.AllowVoteChange = dto.AllowVoteChange;
                        existing.RequireCommandToVote = dto.RequireCommandToVote;
                        existing.CustomVotingCommand = dto.CustomVotingCommand;
                        existing.MaxChoices = dto.MaxChoices;
                        existing.AllowOptionTextVoting = dto.AllowOptionTextVoting;
                        existing.AutoCloseDurationSeconds = dto.AutoCloseDurationSeconds;
                        existing.ClosesAtUtc = dto.ClosesAtUtc;
                        existing.PausedRemainingSeconds = dto.PausedRemainingSeconds;
                        existing.WarningBeforeCloseSeconds = dto.WarningBeforeCloseSeconds;
                        existing.CloseWarningSentAtUtc = dto.CloseWarningSentAtUtc;
                        existing.AnnounceOnAutoClose = dto.AnnounceOnAutoClose;
                        existing.ResultsVisibility = dto.ResultsVisibility;
                        existing.DisplayType = dto.DisplayType;
                        existing.ShowVoteCount = dto.ShowVoteCount;
                        existing.ShowVotePercent = dto.ShowVotePercent;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        existing.ClosedAtUtc = dto.ClosedAtUtc;
                        counts.Updated("polls");
                    }
                    else
                    {
                        counts.Skipped("polls");
                    }

                    continue;
                }

                Guid newId = Guid.CreateVersion7();
                WorkspacePoll created = new()
                {
                    Id = newId,
                    WorkspaceId = workspaceId,
                    Title = dto.Title,
                    Slug = slug,
                    IsPrimary = dto.IsPrimary,
                    Status = dto.Status,
                    EligibilityRulesJson = dto.EligibilityRulesJson,
                    AllowVoteChange = dto.AllowVoteChange,
                    RequireCommandToVote = dto.RequireCommandToVote,
                    CustomVotingCommand = dto.CustomVotingCommand,
                    MaxChoices = dto.MaxChoices,
                    AllowOptionTextVoting = dto.AllowOptionTextVoting,
                    AutoCloseDurationSeconds = dto.AutoCloseDurationSeconds,
                    ClosesAtUtc = dto.ClosesAtUtc,
                    PausedRemainingSeconds = dto.PausedRemainingSeconds,
                    WarningBeforeCloseSeconds = dto.WarningBeforeCloseSeconds,
                    CloseWarningSentAtUtc = dto.CloseWarningSentAtUtc,
                    AnnounceOnAutoClose = dto.AnnounceOnAutoClose,
                    ResultsVisibility = dto.ResultsVisibility,
                    DisplayType = dto.DisplayType,
                    ShowVoteCount = dto.ShowVoteCount,
                    ShowVotePercent = dto.ShowVotePercent,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    ClosedAtUtc = dto.ClosedAtUtc,
                };
                _ = dbContext.WorkspacePolls.Add(created);
                existingPolls[slug] = created;
                pollIdMap[dto.OriginalPollId] = newId;
                counts.Imported("polls");
            }

            Dictionary<Guid, Guid> optionIdMap = [];
            if (archive.PollOptions.Count > 0)
            {
                Dictionary<(Guid, int), WorkspacePollOption> existingOptions = (await dbContext.WorkspacePollOptions
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static o => (o.PollId, o.OptionNumber));

                foreach (PortablePollOptionDto dto in archive.PollOptions)
                {
                    if (!pollIdMap.TryGetValue(dto.OriginalPollId, out Guid targetPollId))
                    {
                        continue;
                    }

                    (Guid, int) key = (targetPollId, dto.OptionNumber);
                    if (existingOptions.TryGetValue(key, out WorkspacePollOption? existing))
                    {
                        optionIdMap[dto.OriginalOptionId] = existing.Id;
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.Label = dto.Label;
                            existing.NormalizedLabel = dto.NormalizedLabel;
                            counts.Updated("pollOptions");
                        }
                        else
                        {
                            counts.Skipped("pollOptions");
                        }

                        continue;
                    }

                    Guid newOptId = Guid.CreateVersion7();
                    WorkspacePollOption created = new()
                    {
                        Id = newOptId,
                        WorkspaceId = workspaceId,
                        PollId = targetPollId,
                        OptionNumber = dto.OptionNumber,
                        Label = dto.Label,
                        NormalizedLabel = dto.NormalizedLabel,
                    };
                    _ = dbContext.WorkspacePollOptions.Add(created);
                    existingOptions[key] = created;
                    optionIdMap[dto.OriginalOptionId] = newOptId;
                    counts.Imported("pollOptions");
                }
            }

            if (archive.PollVotes.Count > 0)
            {
                Dictionary<(Guid, Guid, Guid), WorkspacePollVote> existingVotes = (await dbContext.WorkspacePollVotes
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static v => (v.PollId, v.ViewerProfileId, v.OptionId));

                foreach (PortablePollVoteDto dto in archive.PollVotes)
                {
                    if (!pollIdMap.TryGetValue(dto.OriginalPollId, out Guid targetPollId)
                        || !optionIdMap.TryGetValue(dto.OriginalOptionId, out Guid targetOptionId))
                    {
                        continue;
                    }

                    Guid targetProfileId = profileIdMap.TryGetValue(dto.OriginalViewerProfileId, out Guid mappedProf)
                        ? mappedProf
                        : dto.OriginalViewerProfileId;

                    (Guid, Guid, Guid) key = (targetPollId, targetProfileId, targetOptionId);
                    if (existingVotes.TryGetValue(key, out WorkspacePollVote? existing))
                    {
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.DisplayName = dto.DisplayName;
                            existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                            counts.Updated("pollVotes");
                        }
                        else
                        {
                            counts.Skipped("pollVotes");
                        }

                        continue;
                    }

                    WorkspacePollVote created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PollId = targetPollId,
                        OptionId = targetOptionId,
                        ViewerProfileId = targetProfileId,
                        PlatformId = NormalizeLower(dto.PlatformId),
                        PlatformUserId = NormalizeLower(dto.PlatformUserId),
                        DisplayName = dto.DisplayName,
                        VotedAtUtc = dto.VotedAtUtc == default ? now : dto.VotedAtUtc,
                        UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    };
                    _ = dbContext.WorkspacePollVotes.Add(created);
                    existingVotes[key] = created;
                    counts.Imported("pollVotes");
                }
            }
        }
    }

    /// <summary>
    /// Imports raffles, entries, and winners.
    /// </summary>
    private static async ValueTask ImportRafflesAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> profileIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.Raffles.Count > 0)
        {
            Dictionary<string, WorkspaceRaffle> existingRaffles = (await dbContext.WorkspaceRaffles
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static r => NormalizeLower(r.Slug), StringComparer.Ordinal);
            Dictionary<Guid, Guid> raffleIdMap = [];

            foreach (PortableRaffleDto dto in archive.Raffles)
            {
                string slug = NormalizeLower(dto.Slug);
                if (existingRaffles.TryGetValue(slug, out WorkspaceRaffle? existing))
                {
                    raffleIdMap[dto.OriginalRaffleId] = existing.Id;
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Title = dto.Title;
                        existing.IsPrimary = dto.IsPrimary;
                        existing.Status = dto.Status;
                        existing.Keyword = dto.Keyword;
                        existing.EligibilityRulesJson = dto.EligibilityRulesJson;
                        existing.EntryCostPoints = dto.EntryCostPoints;
                        existing.MaxEntriesPerViewer = dto.MaxEntriesPerViewer;
                        existing.MaxTotalTicketsPerViewer = dto.MaxTotalTicketsPerViewer;
                        existing.RefundOnCancelBeforeDraw = dto.RefundOnCancelBeforeDraw;
                        existing.WeightStackingMode = dto.WeightStackingMode;
                        existing.WeightRulesJson = dto.WeightRulesJson;
                        existing.RemoveWinnerOnRedraw = dto.RemoveWinnerOnRedraw;
                        existing.RepeatWinnerCooldownHours = dto.RepeatWinnerCooldownHours;
                        existing.RepeatWinnerCooldownRaffles = dto.RepeatWinnerCooldownRaffles;
                        existing.AllowRepeatWinnersOverride = dto.AllowRepeatWinnersOverride;
                        existing.WinnerClaimTimeoutSeconds = dto.WinnerClaimTimeoutSeconds;
                        existing.AutoCloseDurationSeconds = dto.AutoCloseDurationSeconds;
                        existing.ClosesAtUtc = dto.ClosesAtUtc;
                        existing.PausedRemainingSeconds = dto.PausedRemainingSeconds;
                        existing.WarningBeforeCloseSeconds = dto.WarningBeforeCloseSeconds;
                        existing.CloseWarningSentAtUtc = dto.CloseWarningSentAtUtc;
                        existing.AnnounceOnAutoClose = dto.AnnounceOnAutoClose;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        existing.ClosedAtUtc = dto.ClosedAtUtc;
                        counts.Updated("raffles");
                    }
                    else
                    {
                        counts.Skipped("raffles");
                    }

                    continue;
                }

                Guid newId = Guid.CreateVersion7();
                WorkspaceRaffle created = new()
                {
                    Id = newId,
                    WorkspaceId = workspaceId,
                    Title = dto.Title,
                    Slug = slug,
                    IsPrimary = dto.IsPrimary,
                    Status = dto.Status,
                    Keyword = dto.Keyword,
                    EligibilityRulesJson = dto.EligibilityRulesJson,
                    EntryCostPoints = dto.EntryCostPoints,
                    MaxEntriesPerViewer = dto.MaxEntriesPerViewer,
                    MaxTotalTicketsPerViewer = dto.MaxTotalTicketsPerViewer,
                    RefundOnCancelBeforeDraw = dto.RefundOnCancelBeforeDraw,
                    WeightStackingMode = dto.WeightStackingMode,
                    WeightRulesJson = dto.WeightRulesJson,
                    RemoveWinnerOnRedraw = dto.RemoveWinnerOnRedraw,
                    RepeatWinnerCooldownHours = dto.RepeatWinnerCooldownHours,
                    RepeatWinnerCooldownRaffles = dto.RepeatWinnerCooldownRaffles,
                    AllowRepeatWinnersOverride = dto.AllowRepeatWinnersOverride,
                    WinnerClaimTimeoutSeconds = dto.WinnerClaimTimeoutSeconds,
                    AutoCloseDurationSeconds = dto.AutoCloseDurationSeconds,
                    ClosesAtUtc = dto.ClosesAtUtc,
                    PausedRemainingSeconds = dto.PausedRemainingSeconds,
                    WarningBeforeCloseSeconds = dto.WarningBeforeCloseSeconds,
                    CloseWarningSentAtUtc = dto.CloseWarningSentAtUtc,
                    AnnounceOnAutoClose = dto.AnnounceOnAutoClose,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    ClosedAtUtc = dto.ClosedAtUtc,
                };
                _ = dbContext.WorkspaceRaffles.Add(created);
                existingRaffles[slug] = created;
                raffleIdMap[dto.OriginalRaffleId] = newId;
                counts.Imported("raffles");
            }

            if (archive.RaffleEntries.Count > 0)
            {
                Dictionary<(Guid, Guid), WorkspaceRaffleEntry> existingEntries = (await dbContext.WorkspaceRaffleEntries
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static e => (e.RaffleId, e.ViewerProfileId));

                foreach (PortableRaffleEntryDto dto in archive.RaffleEntries)
                {
                    if (!raffleIdMap.TryGetValue(dto.OriginalRaffleId, out Guid targetRaffleId))
                    {
                        continue;
                    }

                    Guid targetProfileId = profileIdMap.TryGetValue(dto.OriginalViewerProfileId, out Guid mappedProf)
                        ? mappedProf
                        : dto.OriginalViewerProfileId;

                    (Guid, Guid) key = (targetRaffleId, targetProfileId);
                    if (existingEntries.TryGetValue(key, out WorkspaceRaffleEntry? existing))
                    {
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.DisplayName = dto.DisplayName;
                            existing.PurchasedEntries = dto.PurchasedEntries;
                            existing.BonusEntries = dto.BonusEntries;
                            existing.EffectiveTickets = dto.EffectiveTickets;
                            existing.PointsPaid = dto.PointsPaid;
                            existing.PointsRefunded = dto.PointsRefunded;
                            existing.IsRemovedFromPool = dto.IsRemovedFromPool;
                            existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                            counts.Updated("raffleEntries");
                        }
                        else
                        {
                            counts.Skipped("raffleEntries");
                        }

                        continue;
                    }

                    WorkspaceRaffleEntry created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        RaffleId = targetRaffleId,
                        ViewerProfileId = targetProfileId,
                        PlatformId = NormalizeLower(dto.PlatformId),
                        PlatformUserId = NormalizeLower(dto.PlatformUserId),
                        DisplayName = dto.DisplayName,
                        PurchasedEntries = dto.PurchasedEntries,
                        BonusEntries = dto.BonusEntries,
                        EffectiveTickets = dto.EffectiveTickets,
                        PointsPaid = dto.PointsPaid,
                        PointsRefunded = dto.PointsRefunded,
                        IsRemovedFromPool = dto.IsRemovedFromPool,
                        EnteredAtUtc = dto.EnteredAtUtc == default ? now : dto.EnteredAtUtc,
                        UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    };
                    _ = dbContext.WorkspaceRaffleEntries.Add(created);
                    existingEntries[key] = created;
                    counts.Imported("raffleEntries");
                }
            }

            if (archive.RaffleWinners.Count > 0)
            {
                Dictionary<(Guid, int), WorkspaceRaffleWinner> existingWinners = (await dbContext.WorkspaceRaffleWinners
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static w => (w.RaffleId, w.DrawSequence));

                foreach (PortableRaffleWinnerDto dto in archive.RaffleWinners)
                {
                    if (!raffleIdMap.TryGetValue(dto.OriginalRaffleId, out Guid targetRaffleId))
                    {
                        continue;
                    }

                    Guid targetProfileId = profileIdMap.TryGetValue(dto.OriginalViewerProfileId, out Guid mappedProf)
                        ? mappedProf
                        : dto.OriginalViewerProfileId;

                    (Guid, int) key = (targetRaffleId, dto.DrawSequence);
                    if (existingWinners.TryGetValue(key, out WorkspaceRaffleWinner? existing))
                    {
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.ViewerProfileId = targetProfileId;
                            existing.DisplayName = dto.DisplayName;
                            existing.IsReroll = dto.IsReroll;
                            existing.ClaimDeadlineUtc = dto.ClaimDeadlineUtc;
                            existing.ClaimedAtUtc = dto.ClaimedAtUtc;
                            existing.ClaimedPlatformId = dto.ClaimedPlatformId;
                            existing.ClaimedMessage = dto.ClaimedMessage;
                            counts.Updated("raffleWinners");
                        }
                        else
                        {
                            counts.Skipped("raffleWinners");
                        }

                        continue;
                    }

                    WorkspaceRaffleWinner created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        RaffleId = targetRaffleId,
                        ViewerProfileId = targetProfileId,
                        PlatformId = NormalizeLower(dto.PlatformId),
                        PlatformUserId = NormalizeLower(dto.PlatformUserId),
                        DisplayName = dto.DisplayName,
                        DrawSequence = dto.DrawSequence,
                        IsReroll = dto.IsReroll,
                        ClaimDeadlineUtc = dto.ClaimDeadlineUtc,
                        ClaimedAtUtc = dto.ClaimedAtUtc,
                        ClaimedPlatformId = dto.ClaimedPlatformId,
                        ClaimedMessage = dto.ClaimedMessage,
                        DrawnAtUtc = dto.DrawnAtUtc == default ? now : dto.DrawnAtUtc,
                    };
                    _ = dbContext.WorkspaceRaffleWinners.Add(created);
                    existingWinners[key] = created;
                    counts.Imported("raffleWinners");
                }
            }
        }
    }

    /// <summary>
    /// Imports betting pools, options, and wagers with two-pass <c>WinningOptionId</c> remapping.
    /// </summary>
    private static async ValueTask ImportBettingPoolsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        Dictionary<Guid, Guid> profileIdMap,
        WorkspaceArchiveConflictMode conflictMode,
        ImportCountTracker counts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (archive.BettingPools.Count > 0)
        {
            Dictionary<string, WorkspaceBettingPool> existingPools = (await dbContext.WorkspaceBettingPools
                .AsTracking()
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(static p => NormalizeLower(p.Slug), StringComparer.Ordinal);
            Dictionary<Guid, Guid> poolIdMap = [];
            List<(WorkspaceBettingPool Entity, Guid? OriginalWinningOptionId, bool ApplyWinner)> pendingWinners = [];

            // Pass 1: Insert or update betting pools with WinningOptionId cleared until options are persisted/mapped.
            foreach (PortableBettingPoolDto dto in archive.BettingPools)
            {
                string slug = NormalizeLower(dto.Slug);
                if (existingPools.TryGetValue(slug, out WorkspaceBettingPool? existing))
                {
                    poolIdMap[dto.OriginalPoolId] = existing.Id;
                    if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                    {
                        existing.Title = dto.Title;
                        existing.Status = dto.Status;
                        existing.PayoutMode = dto.PayoutMode;
                        existing.MinBetPoints = dto.MinBetPoints;
                        existing.MaxBetPoints = dto.MaxBetPoints;
                        existing.LockDurationSeconds = dto.LockDurationSeconds;
                        existing.LocksAtUtc = dto.LocksAtUtc;
                        existing.WinningOptionId = null;
                        existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                        existing.LockedAtUtc = dto.LockedAtUtc;
                        existing.ResolvedAtUtc = dto.ResolvedAtUtc;
                        pendingWinners.Add((existing, dto.OriginalWinningOptionId, true));
                        counts.Updated("bettingPools");
                    }
                    else
                    {
                        counts.Skipped("bettingPools");
                    }

                    continue;
                }

                Guid newId = Guid.CreateVersion7();
                WorkspaceBettingPool created = new()
                {
                    Id = newId,
                    WorkspaceId = workspaceId,
                    Title = dto.Title,
                    Slug = slug,
                    Status = dto.Status,
                    PayoutMode = dto.PayoutMode,
                    MinBetPoints = dto.MinBetPoints,
                    MaxBetPoints = dto.MaxBetPoints,
                    LockDurationSeconds = dto.LockDurationSeconds,
                    LocksAtUtc = dto.LocksAtUtc,
                    WinningOptionId = null,
                    CreatedAtUtc = dto.CreatedAtUtc == default ? now : dto.CreatedAtUtc,
                    UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    LockedAtUtc = dto.LockedAtUtc,
                    ResolvedAtUtc = dto.ResolvedAtUtc,
                };
                _ = dbContext.WorkspaceBettingPools.Add(created);
                existingPools[slug] = created;
                poolIdMap[dto.OriginalPoolId] = newId;
                pendingWinners.Add((created, dto.OriginalWinningOptionId, true));
                counts.Imported("bettingPools");
            }

            Dictionary<Guid, Guid> bettingOptionIdMap = [];
            if (archive.BettingOptions.Count > 0)
            {
                Dictionary<(Guid, int), WorkspaceBettingOption> existingOptions = (await dbContext.WorkspaceBettingOptions
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static o => (o.PoolId, o.OptionNumber));

                foreach (PortableBettingOptionDto dto in archive.BettingOptions)
                {
                    if (!poolIdMap.TryGetValue(dto.OriginalPoolId, out Guid targetPoolId))
                    {
                        continue;
                    }

                    (Guid, int) key = (targetPoolId, dto.OptionNumber);
                    if (existingOptions.TryGetValue(key, out WorkspaceBettingOption? existing))
                    {
                        bettingOptionIdMap[dto.OriginalOptionId] = existing.Id;
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.Label = dto.Label;
                            existing.NormalizedLabel = dto.NormalizedLabel;
                            existing.FixedOddsMultiplier = dto.FixedOddsMultiplier;
                            counts.Updated("bettingOptions");
                        }
                        else
                        {
                            counts.Skipped("bettingOptions");
                        }

                        continue;
                    }

                    Guid newOptId = Guid.CreateVersion7();
                    WorkspaceBettingOption created = new()
                    {
                        Id = newOptId,
                        WorkspaceId = workspaceId,
                        PoolId = targetPoolId,
                        OptionNumber = dto.OptionNumber,
                        Label = dto.Label,
                        NormalizedLabel = dto.NormalizedLabel,
                        FixedOddsMultiplier = dto.FixedOddsMultiplier,
                    };
                    _ = dbContext.WorkspaceBettingOptions.Add(created);
                    existingOptions[key] = created;
                    bettingOptionIdMap[dto.OriginalOptionId] = newOptId;
                    counts.Imported("bettingOptions");
                }
            }

            // Pass 2: Remap WinningOptionId now that option IDs are mapped.
            _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            foreach ((WorkspaceBettingPool entity, Guid? originalWinnerId, bool applyWinner) in pendingWinners)
            {
                if (applyWinner && originalWinnerId.HasValue && bettingOptionIdMap.TryGetValue(originalWinnerId.Value, out Guid mappedWinnerId))
                {
                    entity.WinningOptionId = mappedWinnerId;
                }
            }

            if (archive.BettingWagers.Count > 0)
            {
                Dictionary<(Guid, Guid), WorkspaceBettingWager> existingWagers = (await dbContext.WorkspaceBettingWagers
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(static w => (w.PoolId, w.ViewerProfileId));

                foreach (PortableBettingWagerDto dto in archive.BettingWagers)
                {
                    if (!poolIdMap.TryGetValue(dto.OriginalPoolId, out Guid targetPoolId)
                        || !bettingOptionIdMap.TryGetValue(dto.OriginalOptionId, out Guid targetOptionId))
                    {
                        continue;
                    }

                    Guid targetProfileId = profileIdMap.TryGetValue(dto.OriginalViewerProfileId, out Guid mappedProf)
                        ? mappedProf
                        : dto.OriginalViewerProfileId;

                    (Guid, Guid) key = (targetPoolId, targetProfileId);
                    if (existingWagers.TryGetValue(key, out WorkspaceBettingWager? existing))
                    {
                        if (conflictMode == WorkspaceArchiveConflictMode.OverwriteExisting)
                        {
                            existing.OptionId = targetOptionId;
                            existing.DisplayName = dto.DisplayName;
                            existing.AmountPoints = dto.AmountPoints;
                            existing.PayoutPoints = dto.PayoutPoints;
                            existing.IsRefunded = dto.IsRefunded;
                            existing.UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc;
                            counts.Updated("bettingWagers");
                        }
                        else
                        {
                            counts.Skipped("bettingWagers");
                        }

                        continue;
                    }

                    WorkspaceBettingWager created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PoolId = targetPoolId,
                        OptionId = targetOptionId,
                        ViewerProfileId = targetProfileId,
                        PlatformId = NormalizeLower(dto.PlatformId),
                        PlatformUserId = NormalizeLower(dto.PlatformUserId),
                        DisplayName = dto.DisplayName,
                        AmountPoints = dto.AmountPoints,
                        PayoutPoints = dto.PayoutPoints,
                        IsRefunded = dto.IsRefunded,
                        PlacedAtUtc = dto.PlacedAtUtc == default ? now : dto.PlacedAtUtc,
                        UpdatedAtUtc = dto.UpdatedAtUtc == default ? now : dto.UpdatedAtUtc,
                    };
                    _ = dbContext.WorkspaceBettingWagers.Add(created);
                    existingWagers[key] = created;
                    counts.Imported("bettingWagers");
                }
            }
        }
    }
}
