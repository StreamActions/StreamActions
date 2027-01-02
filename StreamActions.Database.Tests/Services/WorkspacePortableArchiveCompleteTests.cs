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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Betting;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Scripting;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Database.Tests.Services;

/// <summary>
/// Comprehensive streaming ZIP <c>.sabackup</c> tests covering full workspace round-trip, conflict modes,
/// excluded-secrets safety, global instance and mega backups, and bounded ZIP security checks.
/// </summary>
public sealed class WorkspacePortableArchiveCompleteTests
{
    #region WorkspaceZipRoundTrip

    /// <summary>
    /// Verifies full workspace ZIP round-trip across core config, automation/scripts, overlays/cups/media, and engagement/loyalty,
    /// including GUID remapping, runtime state reset, zero-secret leakage, and <see cref="ExcludedSecretDescriptor"/> population.
    /// </summary>
    [Fact]
    [Trait("Member", "ExportWorkspaceZipAsync")]
    public async Task ExportAndImportWorkspaceZip_RoundTripsAllCategories_RemapsGuids_AndStripsAllSecrets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-zip-full-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempRoot);
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid sourceWsId) = await factory.SeedWorkspaceAsync(ct);
            (_, Guid targetWsId) = await factory.SeedWorkspaceAsync(ct);
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
            DateTimeOffset now = clock.GetUtcNow();

            LocalFileSystemMediaBlobStore blobStore = new(Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { DataDir = tempRoot },
            }));
            byte[] pngBytes = CreatePng(96, 32, 32);
            string pngSha = Convert.ToHexStringLower(SHA256.HashData(pngBytes));
            MemoryStream pngMs = new(pngBytes);
            await using (pngMs.ConfigureAwait(false))
            {
                await blobStore.WriteIfMissingAsync(sourceWsId, pngSha, pngMs, ct);
            }

            const string secretVal = "ENC_WS_SECRET_SHOULD_NEVER_APPEAR";
            const string oauthTok = "ENC_OAUTH_TOKEN_SHOULD_NEVER_APPEAR";
            const string customOAuthSecret = "ENC_CUSTOM_OAUTH_SECRET_SHOULD_NEVER_APPEAR";
            const string obsPassword = "ENC_OBS_PASSWORD_SHOULD_NEVER_APPEAR";
            const string oidcSecret = "ENC_OIDC_SECRET_SHOULD_NEVER_APPEAR";
            const string verifierHash = "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789";

            Guid cmdGroupId = Guid.CreateVersion7();
            Guid permGroupId = Guid.CreateVersion7();
            Guid filterRuleId = Guid.CreateVersion7();
            Guid targetTaskId = Guid.CreateVersion7();
            Guid callerTaskId = Guid.CreateVersion7();
            Guid assetId = Guid.CreateVersion7();
            Guid overlayId = Guid.CreateVersion7();
            Guid countdownId = Guid.CreateVersion7();
            Guid viewerProfileId = Guid.CreateVersion7();
            Guid queueId = Guid.CreateVersion7();
            Guid pollId = Guid.CreateVersion7();
            Guid pollOptionId = Guid.CreateVersion7();
            Guid raffleId = Guid.CreateVersion7();
            Guid bettingPoolId = Guid.CreateVersion7();
            Guid winningOptionId = Guid.CreateVersion7();

            await using (StreamActionsDbContext db = factory.CreateDbContext())
            {
                Workspace sourceWs = await db.Workspaces.AsTracking().FirstAsync(x => x.Id == sourceWsId, ct);
                sourceWs.RequireExternalOidcLogin = true;
                sourceWs.AllowCustomBotAccountOverride = true;
                sourceWs.AllowAnonymousPublicPages = false;
                sourceWs.AllowViewerLogin = false;
                sourceWs.MfaPasskeyAvailability = MfaMethodAvailability.Allowed;
                sourceWs.MfaTotpAvailability = MfaMethodAvailability.Disabled;
                sourceWs.LoginMfaRequirement = PanelLoginMfaRequirement.RequiredForAll;
                sourceWs.StepUpSudoPolicy = StepUpSudoPolicy.Required;
                sourceWs.RequireVerifierTokenExpiry = true;
                sourceWs.MaxVerifierTokenLifetimeDays = 30;
                sourceWs.BotCulture = "fr-FR";
                sourceWs.TimeZoneId = "Europe/Paris";

                _ = db.WorkspaceCommandGroups.Add(new WorkspaceCommandGroup { Id = cmdGroupId, WorkspaceId = sourceWsId, Name = "ModTools", SortOrder = 2, CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.CustomCommands.Add(new CustomCommand { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, CommandGroupId = cmdGroupId, Trigger = "!deaths", BoundCounterName = "deaths", BoundCounterScopeMode = CounterScopeMode.PerGame, RoutineJson = "{\"say\":\"hi\"}", IsEnabled = true });
                _ = db.WorkspaceTimers.Add(new WorkspaceTimer { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PoolName = "promo", IntervalSeconds = 120, RoutineJson = "{}", CommandTrigger = "promo", IsEnabled = true });
                _ = db.WorkspaceKeywords.Add(new WorkspaceKeyword { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Name = "discord-kw", Pattern = "discord", RoutineJson = "{}", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.PermissionGroups.Add(new PermissionGroup { Id = permGroupId, WorkspaceId = sourceWsId, Name = "Mods" });
                _ = db.PermissionGrants.Add(new PermissionGrant { Id = Guid.CreateVersion7(), GroupId = permGroupId, PermissionKey = "cmd.deaths", State = PermissionState.Allow });
                _ = db.PermissionGroupMembers.Add(new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = permGroupId, PlatformId = "twitch", PlatformUserId = "u-mod", AddedAtUtc = now });
                _ = db.UserPermissionOverrides.Add(new UserPermissionOverride { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PlatformId = "twitch", PlatformUserId = "u-vip", PermissionKey = "cmd.deaths", State = PermissionState.Deny });
                _ = db.WorkspaceCounters.Add(new WorkspaceCounter { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, CounterName = "deaths", ScopeMode = CounterScopeMode.PerGame, GameCategory = "Elden Ring", CurrentValue = 42, UpdatedAtUtc = now });
                _ = db.WorkspaceKeyValueEntries.Add(new WorkspaceKeyValueEntry { WorkspaceId = sourceWsId, TableName = "i18n", Section = "fr-fr", Variable = "hello", Value = "Bonjour" });
                _ = db.WorkspaceEventSettings.Add(new WorkspaceEventSettings { WorkspaceId = sourceWsId, AutoShoutoutOnRaidEnabled = true, AutoShoutoutMinRaidViewers = 10, UpdatedAtUtc = now });
                _ = db.WorkspaceModerationSettings.Add(new WorkspaceModerationSettings { WorkspaceId = sourceWsId, CapsFilterEnabled = true, LockdownActive = true, LockdownReason = "raid", LockdownActivatedAtUtc = now, LockdownExpiresAtUtc = now.AddMinutes(5), UpdatedAtUtc = now });
                _ = db.ModerationFilterRules.Add(new ModerationFilterRule { Id = filterRuleId, WorkspaceId = sourceWsId, Name = "NoSpam", Category = ModerationFilterCategory.BannedPhrases, Pattern = "buy followers", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.BlocklistSubscriptions.Add(new BlocklistSubscription { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Name = "CommunityList", SourceUrl = "https://lists.example.org/list.txt", ETag = "\"cached-etag\"", EntryCount = 99, CachedEntriesJson = "[\"bad\"]", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceExternalTriggers.Add(new WorkspaceExternalTrigger { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Name = "Goal", TriggerSlug = "goal-hit", ActionType = ExternalTriggerActionType.ActionBlock, ConfigJson = "{}", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspacePlatforms.Add(new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "12345", CustomClientId = "cid-tw", EncryptedCustomClientSecret = customOAuthSecret });
                _ = db.WorkspaceObsConnections.Add(new WorkspaceObsConnection { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Host = "obs.local", Port = 4455, UseTls = true, EncryptedPassword = obsPassword, CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.ExternalOidcProviders.Add(new ExternalOidcProvider { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Slug = "ws-sso", DisplayName = "WS SSO", AuthorityUrl = "https://sso.internal.example/auth", ClientId = "oidc-cid", EncryptedClientSecret = oidcSecret, ScopesJson = "[\"openid\"]", IsEnabled = true });
                _ = db.PluginStates.Add(new PluginState { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PluginId = "twitch.ui", IsEnabled = true, SettingsJson = "{\"ok\":true}", UpdatedAtUtc = now });
                _ = db.WorkspaceSecrets.Add(new WorkspaceSecret { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, SecretName = "api_token", EncryptedValue = secretVal, AllowedHostPatternsJson = "[\"api.example.com\"]", Status = CredentialStatus.Active, UpdatedAtUtc = now });
                _ = db.PlatformCredentials.Add(new PlatformCredential { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PlatformId = "twitch", TokenRole = TokenRole.Broadcaster, EncryptedTokenJson = oauthTok, Status = CredentialStatus.Active, UpdatedAtUtc = now });
                _ = db.WorkspaceVerifierTokens.Add(new WorkspaceVerifierToken { Id = Guid.CreateVersion7(), ScopeLevel = VerifierTokenOwnerScope.Workspace, WorkspaceId = sourceWsId, Name = "obs-overlay-tok", TokenHashSha256 = verifierHash, ScopesJson = "[\"overlay:read\"]", ExpiresAtUtc = now.AddDays(7), CreatedAtUtc = now });

                _ = db.WorkspaceActionBlockTasks.Add(new WorkspaceActionBlockTask { Id = targetTaskId, WorkspaceId = sourceWsId, Name = "TargetTask", Blocks = [new DelayActionBlock(10)], UpdatedAtUtc = now });
                _ = db.WorkspaceActionBlockTasks.Add(new WorkspaceActionBlockTask { Id = callerTaskId, WorkspaceId = sourceWsId, Name = "CallerTask", Blocks = [new PerformTaskActionBlock(targetTaskId, new Dictionary<string, string>())], UpdatedAtUtc = now });
                _ = db.WorkspaceActionBlockProfiles.Add(new WorkspaceActionBlockProfile { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Name = "FollowProf", AttachedTaskId = callerTaskId, Trigger = new ProfileTriggerDefinition { TriggerId = "twitch.follow" }, UpdatedAtUtc = now });
                _ = db.WorkspaceScripts.Add(new WorkspaceScript { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Path = "scripts/greet.js", Code = "export default () => 1;", RegisteredCommands = [new ScriptCommandRegistration("greet")], UpdatedAtUtc = now });

                _ = db.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset { Id = assetId, WorkspaceId = sourceWsId, VfsPath = "alerts/logo.png", DisplayName = "Logo", MimeType = "image/png", SizeBytes = pngBytes.Length, Sha256 = pngSha, CreatedAtUtc = now });
                _ = db.WorkspaceOverlays.Add(new WorkspaceOverlay { Id = overlayId, WorkspaceId = sourceWsId, Name = "Main", Slug = "main", EditorReferenceAssetId = assetId, DefinitionJson = "{}", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceAnnouncementQueueStates.Add(new WorkspaceAnnouncementQueueState { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, ChannelName = "default", IsTtsMuted = true, ActivePauseReasons = QueuePauseReason.Manual, IsStreamOnline = true, PostStreamGraceExpiresAtUtc = now.AddMinutes(10), UpdatedAtUtc = now });
                _ = db.WorkspaceCountdownTimers.Add(new WorkspaceCountdownTimer { Id = countdownId, WorkspaceId = sourceWsId, Name = "Subathon", TimerSlug = "subathon", InitialDurationSeconds = 3600, RunStatus = CountdownTimerRunStatus.Running, SessionState = CountdownTimerSessionState.ActiveInUse, RemainingSecondsAtAnchor = 123, UpdatedAtUtc = now, CreatedAtUtc = now });
                _ = db.WorkspaceCountdownTimerPlatformTriggers.Add(new WorkspaceCountdownTimerPlatformTrigger { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, TimerId = countdownId, PlatformId = "twitch", ConfigJson = "{\"bits\":10}", UpdatedAtUtc = now });
                _ = db.WorkspaceOverlayCupStates.Add(new WorkspaceOverlayCupState { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, CupSlug = "tip-jar", OverlayId = overlayId, BackgroundAssetId = assetId, ForegroundAssetId = assetId, UpdatedAtUtc = now });

                _ = db.WorkspaceEngagementSettings.Add(new WorkspaceEngagementSettings { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, MaxActivePolls = 3, NextQuoteNumber = 5, UpdatedAtUtc = now });
                _ = db.WorkspaceQuotes.Add(new WorkspaceQuote { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, QuoteNumber = 1, Text = "GG", AuthorDisplayName = "Mod", CreatedAtUtc = now });
                _ = db.WorkspaceLoyaltySettings.Add(new WorkspaceLoyaltySettings { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, CurrencySingularName = "coin", CurrencyPluralName = "coins", UpdatedAtUtc = now });
                _ = db.WorkspaceLoyaltyStoreItems.Add(new WorkspaceLoyaltyStoreItem { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, Slug = "hydrate", Title = "Hydrate", CostPoints = 50, ItemType = LoyaltyStoreItemType.ActionBlockTask, ActionTaskId = targetTaskId, CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceSongRequestSettings.Add(new WorkspaceSongRequestSettings { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, MaxDurationSeconds = 300, UpdatedAtUtc = now });
                _ = db.WorkspaceSongBackupItems.Add(new WorkspaceSongBackupItem { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, VideoId = "dQw4w9WgXcQ", Title = "Backup", SortOrder = 1, AddedAtUtc = now });
                _ = db.WorkspaceSongBlocklistEntries.Add(new WorkspaceSongBlocklistEntry { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, EntryType = SongBlocklistEntryType.VideoId, TargetId = "badVideo123", CreatedAtUtc = now });
                _ = db.WorkspaceMinigameSettings.Add(new WorkspaceMinigameSettings { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, RollMaxSides = 20, UpdatedAtUtc = now });
                _ = db.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile { Id = viewerProfileId, WorkspaceId = sourceWsId, LastKnownLogin = "alice", LastKnownDisplayName = "Alice", Points = 900, UpdatedAtUtc = now });
                _ = db.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, ViewerProfileId = viewerProfileId, PlatformId = "twitch", PlatformUserId = "a-1", NormalizedLogin = "alice", DisplayName = "Alice", IsPrimary = true, LinkedAtUtc = now });
                _ = db.WorkspaceViewerQueues.Add(new WorkspaceViewerQueue { Id = queueId, WorkspaceId = sourceWsId, Title = "Play", Slug = "play", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceViewerQueueEntries.Add(new WorkspaceViewerQueueEntry { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, QueueId = queueId, ViewerProfileId = viewerProfileId, PlatformId = "twitch", PlatformUserId = "a-1", DisplayName = "Alice", Position = 1, JoinedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspacePolls.Add(new WorkspacePoll { Id = pollId, WorkspaceId = sourceWsId, Title = "Map?", Slug = "map", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspacePollOptions.Add(new WorkspacePollOption { Id = pollOptionId, WorkspaceId = sourceWsId, PollId = pollId, OptionNumber = 1, Label = "Mirage", NormalizedLabel = "mirage" });
                _ = db.WorkspacePollVotes.Add(new WorkspacePollVote { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PollId = pollId, OptionId = pollOptionId, ViewerProfileId = viewerProfileId, PlatformId = "twitch", PlatformUserId = "a-1", DisplayName = "Alice", VotedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceRaffles.Add(new WorkspaceRaffle { Id = raffleId, WorkspaceId = sourceWsId, Title = "Giveaway", Slug = "giveaway", CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceRaffleEntries.Add(new WorkspaceRaffleEntry { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, RaffleId = raffleId, ViewerProfileId = viewerProfileId, PlatformId = "twitch", PlatformUserId = "a-1", DisplayName = "Alice", PurchasedEntries = 2, EffectiveTickets = 2, EnteredAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceRaffleWinners.Add(new WorkspaceRaffleWinner { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, RaffleId = raffleId, ViewerProfileId = viewerProfileId, PlatformId = "twitch", PlatformUserId = "a-1", DisplayName = "Alice", DrawSequence = 1, DrawnAtUtc = now });
                _ = db.WorkspaceBettingPools.Add(new WorkspaceBettingPool { Id = bettingPoolId, WorkspaceId = sourceWsId, Title = "Win?", Slug = "win", WinningOptionId = winningOptionId, Status = BettingPoolStatus.Resolved, CreatedAtUtc = now, UpdatedAtUtc = now });
                _ = db.WorkspaceBettingOptions.Add(new WorkspaceBettingOption { Id = winningOptionId, WorkspaceId = sourceWsId, PoolId = bettingPoolId, OptionNumber = 1, Label = "Yes", NormalizedLabel = "yes" });
                _ = db.WorkspaceBettingWagers.Add(new WorkspaceBettingWager { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PoolId = bettingPoolId, OptionId = winningOptionId, ViewerProfileId = viewerProfileId, PlatformId = "twitch", PlatformUserId = "a-1", DisplayName = "Alice", AmountPoints = 100, PlacedAtUtc = now, UpdatedAtUtc = now });
                _ = db.UserModerationRecords.Add(new UserModerationRecord { Id = Guid.CreateVersion7(), WorkspaceId = sourceWsId, PlatformId = "twitch", PlatformUserId = "a-1", Username = "alice", FilterCategory = ModerationFilterCategory.BannedPhrases, StrikeCount = 2, LastMatchedRuleId = filterRuleId, UpdatedAtUtc = now });

                _ = await db.SaveChangesAsync(ct);
            }

            WorkspacePortableArchiveService service = new(factory, clock, blobStore);
            using MemoryStream zipStream = new();
            await service.ExportWorkspaceZipAsync(sourceWsId, zipStream, new WorkspaceBackupOptions { IncludeMediaAssets = true }, ct);

            // Verify zero secret / ciphertext / hash / clickable URL leakage in manifest and ZIP payload.
            zipStream.Position = 0;
            using (ZipArchive inspectZip = new(zipStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                _ = inspectZip.GetEntry($"blobs/{pngSha}").Should().NotBeNull();
                ZipArchiveEntry manifestEntry = inspectZip.GetEntry("manifest.json")!;
                Stream manifestStream = await manifestEntry.OpenAsync(ct).ConfigureAwait(true);
                await using (manifestStream.ConfigureAwait(false))
                {
                    using StreamReader sr = new(manifestStream);
                    string manifestJson = await sr.ReadToEndAsync(ct);
                    _ = manifestJson.Should().NotContain(secretVal)
                        .And.NotContain(oauthTok)
                        .And.NotContain(customOAuthSecret)
                        .And.NotContain(obsPassword)
                        .And.NotContain(oidcSecret)
                        .And.NotContain(verifierHash)
                        .And.NotContain("cached-etag")
                        .And.NotContain("mediaBlobs");
                }
            }

            zipStream.Position = 0;
            WorkspaceArchiveImportSummary summary = await service.ImportWorkspaceZipAsync(
                targetWsId,
                zipStream,
                WorkspaceArchiveConflictMode.OverwriteExisting,
                ct);

            _ = summary.RestoredMediaBlobCount.Should().Be(1);
            _ = summary.ExcludedSecrets.Select(static s => s.Category).Should().Contain([
                ExcludedSecretCategory.WorkspaceSecret,
                ExcludedSecretCategory.PlatformOAuthToken,
                ExcludedSecretCategory.WorkspaceCustomPlatformOAuthSecret,
                ExcludedSecretCategory.ObsWebSocketPassword,
                ExcludedSecretCategory.WorkspaceOidcClientSecret,
                ExcludedSecretCategory.WorkspaceVerifierToken,
            ]);
            _ = summary.ExcludedSecrets.Should().OnlyContain(static s => s.SafeContextJson == null || !s.SafeContextJson.Contains("https://", StringComparison.OrdinalIgnoreCase));

            await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
            Workspace importedWs = await verifyDb.Workspaces.FirstAsync(x => x.Id == targetWsId, ct);
            _ = importedWs.BotCulture.Should().Be("fr-FR");
            _ = importedWs.TimeZoneId.Should().Be("Europe/Paris");
            _ = importedWs.RequireVerifierTokenExpiry.Should().BeTrue();
            _ = importedWs.MaxVerifierTokenLifetimeDays.Should().Be(30);

            WorkspaceCommandGroup importedGroup = await verifyDb.WorkspaceCommandGroups.FirstAsync(x => x.WorkspaceId == targetWsId && x.Name == "ModTools", ct);
            CustomCommand importedCmd = await verifyDb.CustomCommands.FirstAsync(x => x.WorkspaceId == targetWsId && x.Trigger == "!deaths", ct);
            _ = importedCmd.CommandGroupId.Should().Be(importedGroup.Id);
            _ = importedCmd.BoundCounterScopeMode.Should().Be(CounterScopeMode.PerGame);

            WorkspaceModerationSettings importedMod = await verifyDb.WorkspaceModerationSettings.FirstAsync(x => x.WorkspaceId == targetWsId, ct);
            _ = importedMod.CapsFilterEnabled.Should().BeTrue();
            _ = importedMod.LockdownActive.Should().BeFalse();
            _ = importedMod.LockdownReason.Should().BeNull();

            BlocklistSubscription importedSub = await verifyDb.BlocklistSubscriptions.FirstAsync(x => x.WorkspaceId == targetWsId && x.Name == "CommunityList", ct);
            _ = importedSub.ETag.Should().BeNull();
            _ = importedSub.CachedEntriesJson.Should().Be("[]");

            WorkspaceActionBlockTask importedTargetTask = await verifyDb.WorkspaceActionBlockTasks.FirstAsync(x => x.WorkspaceId == targetWsId && x.Name == "TargetTask", ct);
            WorkspaceActionBlockTask importedCallerTask = await verifyDb.WorkspaceActionBlockTasks.FirstAsync(x => x.WorkspaceId == targetWsId && x.Name == "CallerTask", ct);
            _ = importedCallerTask.Blocks.OfType<PerformTaskActionBlock>().Single().TargetTaskId.Should().Be(importedTargetTask.Id);

            WorkspaceLoyaltyStoreItem importedStoreItem = await verifyDb.WorkspaceLoyaltyStoreItems.FirstAsync(x => x.WorkspaceId == targetWsId && x.Slug == "hydrate", ct);
            _ = importedStoreItem.ActionTaskId.Should().Be(importedTargetTask.Id);

            WorkspaceAnnouncementQueueState importedQueueState = await verifyDb.WorkspaceAnnouncementQueueStates.FirstAsync(x => x.WorkspaceId == targetWsId, ct);
            _ = importedQueueState.IsTtsMuted.Should().BeTrue();
            _ = importedQueueState.ActivePauseReasons.Should().Be(QueuePauseReason.None);
            _ = importedQueueState.IsStreamOnline.Should().BeFalse();

            WorkspaceCountdownTimer importedTimer = await verifyDb.WorkspaceCountdownTimers.FirstAsync(x => x.WorkspaceId == targetWsId && x.TimerSlug == "subathon", ct);
            _ = importedTimer.RunStatus.Should().Be(CountdownTimerRunStatus.Stopped);
            _ = importedTimer.RemainingSecondsAtAnchor.Should().Be(3600);

            WorkspaceOverlay importedOverlay = await verifyDb.WorkspaceOverlays.FirstAsync(x => x.WorkspaceId == targetWsId && x.Slug == "main", ct);
            WorkspaceMediaAsset importedAsset = await verifyDb.WorkspaceMediaAssets.FirstAsync(x => x.WorkspaceId == targetWsId && x.VfsPath == "alerts/logo.png", ct);
            WorkspaceOverlayCupState importedCup = await verifyDb.WorkspaceOverlayCupStates.FirstAsync(x => x.WorkspaceId == targetWsId && x.CupSlug == "tip-jar", ct);
            _ = importedCup.OverlayId.Should().Be(importedOverlay.Id);
            _ = importedCup.BackgroundAssetId.Should().Be(importedAsset.Id);
            _ = importedCup.ForegroundAssetId.Should().Be(importedAsset.Id);

            WorkspaceBettingPool importedPool = await verifyDb.WorkspaceBettingPools.FirstAsync(x => x.WorkspaceId == targetWsId && x.Slug == "win", ct);
            WorkspaceBettingOption importedWinOpt = await verifyDb.WorkspaceBettingOptions.FirstAsync(x => x.PoolId == importedPool.Id && x.OptionNumber == 1, ct);
            _ = importedPool.WinningOptionId.Should().Be(importedWinOpt.Id);

            ModerationFilterRule importedRule = await verifyDb.ModerationFilterRules.FirstAsync(x => x.WorkspaceId == targetWsId && x.Name == "NoSpam", ct);
            UserModerationRecord importedModRecord = await verifyDb.UserModerationRecords.FirstAsync(x => x.WorkspaceId == targetWsId, ct);
            _ = importedModRecord.LastMatchedRuleId.Should().Be(importedRule.Id);

            // Re-import with SkipExisting skips existing rows cleanly without throwing.
            zipStream.Position = 0;
            WorkspaceArchiveImportSummary skippedSummary = await service.ImportWorkspaceZipAsync(targetWsId, zipStream, WorkspaceArchiveConflictMode.SkipExisting, ct);
            _ = skippedSummary.SkippedCounts.Should().ContainKey("commands");
            _ = skippedSummary.ImportedCounts.Should().BeEmpty();
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region GlobalInstanceZipRoundTrip

    /// <summary>
    /// Verifies global instance and mega-backup ZIP export/import, excluding local fingerprints and encrypted OAuth blobs,
    /// mapping workspace slugs on assignments and HTTP allowlist entries, creating missing workspaces with fallback owner,
    /// and aggregating <see cref="ExcludedSecretDescriptor"/> entries.
    /// </summary>
    [Fact]
    [Trait("Member", "ExportGlobalZipAsync")]
    public async Task ExportAndImportGlobalZip_MegaBackupRoundTripsGlobalAndWorkspaces_WithoutLeakingSecrets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory sourceFactory = new();
        (_, Guid wsId) = await sourceFactory.SeedWorkspaceAsync(ct);
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 4, 1, 8, 0, 0, TimeSpan.Zero));
        DateTimeOffset now = clock.GetUtcNow();

        const string encryptedOAuthBlob = "ENC_GLOBAL_OAUTH_CONFIG_NEVER_EXPORTED";
        const string rootTokenHash = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";
        string wsSlug;

        await using (StreamActionsDbContext db = sourceFactory.CreateDbContext())
        {
            Workspace ws = await db.Workspaces.FirstAsync(x => x.Id == wsId, ct);
            wsSlug = ws.Slug;
            Guid globalGroupId = Guid.CreateVersion7();

            _ = db.InstanceSettings.Add(new InstanceSettings
            {
                Id = Guid.CreateVersion7(),
                AnonymousInstallId = Guid.NewGuid(),
                InstanceName = "PrimaryHost",
                EncryptedPlatformOAuthConfigJson = encryptedOAuthBlob,
                DpapiRootKeyBackupFingerprint = "LOCAL_DPAPI_FP",
                DismissedUnsignedPluginFingerprint = "LOCAL_UNSIGNED_FP",
                MaxConcurrentGlobalBackups = 4,
                UpdatedAtUtc = now,
            });
            _ = db.PermissionGroups.Add(new PermissionGroup { Id = globalGroupId, WorkspaceId = null, Name = "ProPlan", MaxReadyBackupsPerWorkspace = 5 });
            _ = db.PermissionGrants.Add(new PermissionGrant { Id = Guid.CreateVersion7(), GroupId = globalGroupId, PermissionKey = "ui.workspace.backup", State = PermissionState.Allow });
            _ = db.WorkspaceGlobalGroupAssignments.Add(new WorkspaceGlobalGroupAssignment { Id = Guid.CreateVersion7(), WorkspaceId = wsId, GlobalGroupId = globalGroupId, AssignedAtUtc = now });
            _ = db.BlocklistSubscriptions.Add(new BlocklistSubscription { Id = Guid.CreateVersion7(), WorkspaceId = null, Name = "GlobalList", SourceUrl = "https://lists.example.org/global.txt", ETag = "\"g-etag\"", CachedEntriesJson = "[\"x\"]", CreatedAtUtc = now, UpdatedAtUtc = now });
            _ = db.PluginStates.Add(new PluginState { Id = Guid.CreateVersion7(), WorkspaceId = null, PluginId = "core.moderation", IsEnabled = true, SettingsJson = "{}", UpdatedAtUtc = now });
            _ = db.PluginRepositories.Add(new PluginRepositoryEntity { Id = Guid.CreateVersion7(), RepositoryId = "official", Name = "Official", IndexUrl = "https://plugins.example.org/index.json", LastETag = "\"r-etag\"", CreatedAtUtc = now, UpdatedAtUtc = now });
            _ = db.PluginTrustedKeys.Add(new PluginTrustedKeyEntity { Id = Guid.CreateVersion7(), KeyId = "k1", PublisherId = "pub", Algorithm = "ML-DSA-65", PublicKeyPem = "-----BEGIN PUBLIC KEY-----\nabc\n-----END PUBLIC KEY-----", AddedAtUtc = now, UpdatedAtUtc = now });
            _ = db.ExternalHttpAllowlistEntries.Add(new ExternalHttpAllowlistEntry { Id = Guid.CreateVersion7(), Label = "LAN", Scheme = "http", Authority = "10.0.0.5:8080", AbsolutePath = "/hook", AuthorizedWorkspaceIdsJson = $"[\"{wsId:D}\"]", CreatedAtUtc = now, UpdatedAtUtc = now });
            _ = db.ExternalOidcProviders.Add(new ExternalOidcProvider { Id = Guid.CreateVersion7(), WorkspaceId = null, Slug = "global-sso", DisplayName = "Global SSO", AuthorityUrl = "https://sso.global.example", ClientId = "g-cid", EncryptedClientSecret = "ENC_GLOBAL_OIDC", ScopesJson = "[\"openid\"]", IsEnabled = true });
            _ = db.PlatformCredentials.Add(new PlatformCredential { Id = Guid.CreateVersion7(), WorkspaceId = null, PlatformId = "twitch", TokenRole = TokenRole.BotChat, EncryptedTokenJson = "ENC_BOT_TOK", Status = CredentialStatus.Active, UpdatedAtUtc = now });
            _ = db.WorkspaceVerifierTokens.Add(new WorkspaceVerifierToken { Id = Guid.CreateVersion7(), ScopeLevel = VerifierTokenOwnerScope.Root, WorkspaceId = null, Name = "root-ci-pat", TokenHashSha256 = rootTokenHash, ScopesJson = "[\"root:backup\"]", CreatedAtUtc = now });
            _ = db.CustomCommands.Add(new CustomCommand { Id = Guid.CreateVersion7(), WorkspaceId = wsId, Trigger = "!mega", RoutineJson = "{}", IsEnabled = true });
            _ = db.WorkspaceSecrets.Add(new WorkspaceSecret { Id = Guid.CreateVersion7(), WorkspaceId = wsId, SecretName = "ws_mega_secret", EncryptedValue = "ENC_MEGA_WS_SECRET", AllowedHostPatternsJson = "[]", UpdatedAtUtc = now });
            _ = await db.SaveChangesAsync(ct);
        }

        WorkspacePortableArchiveService sourceService = new(sourceFactory, clock);
        using MemoryStream megaZip = new();
        await sourceService.ExportGlobalZipAsync(megaZip, new GlobalInstanceBackupOptions { IncludeAllWorkspaces = true }, ct);

        megaZip.Position = 0;
        using (ZipArchive inspect = new(megaZip, ZipArchiveMode.Read, leaveOpen: true))
        {
            _ = inspect.GetEntry("global-manifest.json").Should().NotBeNull();
            _ = inspect.GetEntry($"workspaces/{wsId:N}/manifest.json").Should().NotBeNull();
            Stream globalManifestStream = await inspect.GetEntry("global-manifest.json")!.OpenAsync(ct).ConfigureAwait(true);
            await using (globalManifestStream.ConfigureAwait(false))
            {
                using StreamReader sr = new(globalManifestStream);
                string json = await sr.ReadToEndAsync(ct);
                _ = json.Should().NotContain(encryptedOAuthBlob)
                    .And.NotContain("LOCAL_DPAPI_FP")
                    .And.NotContain("LOCAL_UNSIGNED_FP")
                    .And.NotContain("ENC_GLOBAL_OIDC")
                    .And.NotContain("ENC_BOT_TOK")
                    .And.NotContain(rootTokenHash);
            }
        }

        using TestSqliteContextFactory targetFactory = new();
        Guid targetOwnerId = Guid.CreateVersion7();
        Guid originalTargetInstallId = Guid.NewGuid();
        await using (StreamActionsDbContext initTarget = targetFactory.CreateDbContext())
        {
            _ = initTarget.PanelUsers.Add(new PanelUser { Id = targetOwnerId, DisplayName = "Root", IsRoot = true, CreatedAtUtc = now });
            _ = initTarget.InstanceSettings.Add(new InstanceSettings
            {
                Id = Guid.CreateVersion7(),
                AnonymousInstallId = originalTargetInstallId,
                InstanceName = "OldName",
                EncryptedPlatformOAuthConfigJson = "KEEP_ME",
                DpapiRootKeyBackupFingerprint = "KEEP_FP",
                UpdatedAtUtc = now,
            });
            _ = await initTarget.SaveChangesAsync(ct);
        }

        WorkspacePortableArchiveService targetService = new(targetFactory, clock);
        megaZip.Position = 0;
        GlobalInstanceArchiveImportSummary summary = await targetService.ImportGlobalZipAsync(
            megaZip,
            WorkspaceArchiveConflictMode.OverwriteExisting,
            fallbackOwnerUserId: targetOwnerId,
            ct);

        _ = summary.WorkspaceSummaries.Should().ContainSingle();
        _ = summary.ExcludedSecrets.Select(static s => s.Category).Should().Contain([
            ExcludedSecretCategory.InstancePlatformOAuthSecret,
            ExcludedSecretCategory.InstanceBotOAuthToken,
            ExcludedSecretCategory.GlobalOidcClientSecret,
            ExcludedSecretCategory.RootApiToken,
            ExcludedSecretCategory.DataProtectionRootKey,
            ExcludedSecretCategory.WorkspaceSecret,
        ]);

        await using StreamActionsDbContext verifyDb = targetFactory.CreateDbContext();
        InstanceSettings restoredSettings = await verifyDb.InstanceSettings.FirstAsync(ct);
        _ = restoredSettings.InstanceName.Should().Be("PrimaryHost");
        _ = restoredSettings.MaxConcurrentGlobalBackups.Should().Be(4);
        _ = restoredSettings.AnonymousInstallId.Should().Be(originalTargetInstallId);
        _ = restoredSettings.EncryptedPlatformOAuthConfigJson.Should().Be("KEEP_ME");
        _ = restoredSettings.DpapiRootKeyBackupFingerprint.Should().Be("KEEP_FP");

        Workspace restoredWs = await verifyDb.Workspaces.FirstAsync(x => x.Slug == wsSlug, ct);
        _ = (await verifyDb.CustomCommands.AnyAsync(x => x.WorkspaceId == restoredWs.Id && x.Trigger == "!mega", ct)).Should().BeTrue();
        PermissionGroup restoredGroup = await verifyDb.PermissionGroups.FirstAsync(x => x.WorkspaceId == null && x.Name == "ProPlan", ct);
        _ = (await verifyDb.WorkspaceGlobalGroupAssignments.AnyAsync(x => x.WorkspaceId == restoredWs.Id && x.GlobalGroupId == restoredGroup.Id, ct)).Should().BeTrue();
        ExternalHttpAllowlistEntry allowEntry = await verifyDb.ExternalHttpAllowlistEntries.FirstAsync(ct);
        _ = allowEntry.AuthorizedWorkspaceIdsJson.Should().Contain(restoredWs.Id.ToString("D"));
    }

    #endregion

    #region ZipSecurityValidation

    /// <summary>
    /// Verifies rejection of non-ZIP payloads, scope mismatches, zip-slip paths, POSIX symlinks, entry-count overflow,
    /// and compression-ratio bombs.
    /// </summary>
    [Fact]
    [Trait("Member", "ImportWorkspaceZipAsync")]
    public async Task ImportZip_RejectsInvalidSignature_ScopeMismatch_ZipSlip_Symlink_EntryCap_AndCompressionBomb()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        WorkspacePortableArchiveService service = new(factory, TimeProvider.System);

        // Non-ZIP (GZip) signature rejected.
        using (MemoryStream gz = new())
        {
            GZipStream s = new(gz, CompressionLevel.Fastest, leaveOpen: true);
            await using (s.ConfigureAwait(false))
            {
                await s.WriteAsync(Encoding.UTF8.GetBytes("{}"), ct);
            }

            gz.Position = 0;
            Func<Task> act = async () => _ = await service.ImportWorkspaceZipAsync(wsId, gz, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*PK signature*");
        }

        // Scope mismatch: global archive into workspace import and vice versa.
        using (MemoryStream globalZip = new())
        {
            await service.ExportGlobalZipAsync(globalZip, new GlobalInstanceBackupOptions(), ct);
            globalZip.Position = 0;
            Func<Task> act = async () => _ = await service.ImportWorkspaceZipAsync(wsId, globalZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>();
        }

        using (MemoryStream wsZip = new())
        {
            await service.ExportWorkspaceZipAsync(wsId, wsZip, new WorkspaceBackupOptions(), ct);
            wsZip.Position = 0;
            Func<Task> act = async () => _ = await service.ImportGlobalZipAsync(wsZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>();
        }

        // Zip-slip path rejected.
        using (MemoryStream slipZip = new())
        {
            using (ZipArchive zip = new(slipZip, ZipArchiveMode.Create, leaveOpen: true))
            {
                _ = zip.CreateEntry("../evil.json");
            }

            slipZip.Position = 0;
            Func<Task> act = async () => _ = await service.ImportWorkspaceZipAsync(wsId, slipZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*traversal*");
        }

        // POSIX symlink rejected.
        using (MemoryStream symlinkZip = new())
        {
            using (ZipArchive zip = new(symlinkZip, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry entry = zip.CreateEntry("manifest.json");
                entry.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
            }

            symlinkZip.Position = 0;
            Func<Task> act = async () => _ = await service.ImportWorkspaceZipAsync(wsId, symlinkZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*symbolic link*");
        }

        // Entry count cap (> 4096) rejected.
        using (MemoryStream tooManyEntriesZip = new())
        {
            using (ZipArchive zip = new(tooManyEntriesZip, ZipArchiveMode.Create, leaveOpen: true))
            {
                for (int i = 0; i <= WorkspacePortableArchiveService.MaxWorkspaceZipEntries; i++)
                {
                    _ = zip.CreateEntry($"f/{i}.txt", CompressionLevel.NoCompression);
                }
            }

            tooManyEntriesZip.Position = 0;
            Func<Task> act = async () => _ = await service.ImportWorkspaceZipAsync(wsId, tooManyEntriesZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*entries*");
        }

        // Compression-ratio bomb (> 100:1 above 1 MiB) rejected.
        using (MemoryStream bombZip = new())
        {
            using (ZipArchive zip = new(bombZip, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry entry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                Stream es = await entry.OpenAsync(ct).ConfigureAwait(true);
                await using (es.ConfigureAwait(false))
                {
                    byte[] zeros = new byte[2 * 1024 * 1024];
                    await es.WriteAsync(zeros, ct);
                }
            }

            bombZip.Position = 0;
            Func<Task> act = async () => _ = await service.ImportWorkspaceZipAsync(wsId, bombZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*compression ratio*");
        }
    }

    #endregion

    /// <summary>
    /// Builds a valid PNG byte payload with the requested length and IHDR dimensions.
    /// </summary>
    private static byte[] CreatePng(int totalLength, int width, int height)
    {
        byte[] bytes = new byte[totalLength];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), (uint)height);
        return bytes;
    }

    /// <summary>
    /// Best-effort recursive deletion helper for temporary directories.
    /// </summary>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore cleanup errors.
        }
    }
}
