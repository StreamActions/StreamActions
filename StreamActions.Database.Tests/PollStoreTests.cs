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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Polls;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="PollStore"/> and DI registration in <see cref="ServiceCollectionExtensions"/>.
/// </summary>
public sealed class PollStoreTests
{
    #region PollStore

    /// <summary>
    /// Verifies that <see cref="PollStore"/> persists polls, options, and votes, enforces atomic primary uniqueness,
    /// supports atomic multi-choice vote replacement and reset, queries active votes and due timers cleanly on SQLite,
    /// and cascade-deletes options and votes on deletion.
    /// </summary>
    [Fact]
    [Trait("Member", "PollStore")]
    public async Task PollStore_PersistencePrimaryConstraintsAndCascadeDelete_WorkOnSqlite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        PollStore store = new(factory);
        DateTimeOffset t0 = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

        Guid pollAId = Guid.CreateVersion7();
        Guid optA1Id = Guid.CreateVersion7();
        Guid optA2Id = Guid.CreateVersion7();

        WorkspacePoll pollA = new()
        {
            Id = pollAId,
            WorkspaceId = workspaceId,
            Title = "Poll A",
            Slug = "poll-a",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            RequireCommandToVote = false,
            CustomVotingCommand = "polla",
            MaxChoices = 2,
            ClosesAtUtc = t0.AddMinutes(5),
            WarningBeforeCloseSeconds = 60,
            ResultsVisibility = PollResultsVisibility.AfterVoting,
            DisplayType = PollDisplayType.DonutChart,
            ShowVoteCount = true,
            ShowVotePercent = false,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
            Options =
            {
                new WorkspacePollOption { Id = optA1Id, WorkspaceId = workspaceId, PollId = pollAId, OptionNumber = 1, Label = "Alpha", NormalizedLabel = "alpha" },
                new WorkspacePollOption { Id = optA2Id, WorkspaceId = workspaceId, PollId = pollAId, OptionNumber = 2, Label = "Beta", NormalizedLabel = "beta" },
            },
        };

        _ = await store.UpsertPollAsync(pollA, replaceOptions: true, ct);

        // Duplicate slug within workspace violates unique index (WorkspaceId, Slug).
        Guid dupSlugId = Guid.CreateVersion7();
        Func<Task> duplicateSlugAct = async () => _ = await store.UpsertPollAsync(new WorkspacePoll
        {
            Id = dupSlugId,
            WorkspaceId = workspaceId,
            Title = "Duplicate Slug",
            Slug = "poll-a",
            Status = EngagementInstanceStatus.Draft,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, replaceOptions: true, ct).ConfigureAwait(false);
        _ = await duplicateSlugAct.Should().ThrowAsync<DbUpdateException>();

        // Second active primary poll demotes Poll A atomically.
        Guid pollBId = Guid.CreateVersion7();
        _ = await store.UpsertPollAsync(new WorkspacePoll
        {
            Id = pollBId,
            WorkspaceId = workspaceId,
            Title = "Poll B",
            Slug = "poll-b",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            CreatedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
            Options =
            {
                new WorkspacePollOption { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PollId = pollBId, OptionNumber = 1, Label = "Yes", NormalizedLabel = "yes" },
                new WorkspacePollOption { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PollId = pollBId, OptionNumber = 2, Label = "No", NormalizedLabel = "no" },
            },
        }, replaceOptions: true, ct);

        WorkspacePoll? primary = await store.GetPrimaryActiveAsync(workspaceId, includeDetails: false, ct);
        _ = primary.Should().NotBeNull();
        _ = primary!.Id.Should().Be(pollBId);

        WorkspacePoll? reloadedA = await store.GetByIdAsync(workspaceId, pollAId, includeDetails: true, ct);
        _ = reloadedA!.IsPrimary.Should().BeFalse();
        _ = reloadedA.RequireCommandToVote.Should().BeTrue();
        _ = reloadedA.Options.Select(static o => o.Label).Should().Equal("Alpha", "Beta");

        // Unique vote constraint (PollId, ViewerProfileId, OptionId).
        Guid viewerId = Guid.CreateVersion7();
        await using (StreamActionsDbContext rawDb = factory.CreateDbContext())
        {
            _ = rawDb.WorkspacePollVotes.Add(new WorkspacePollVote
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PollId = pollAId,
                OptionId = optA1Id,
                ViewerProfileId = viewerId,
                PlatformId = "twitch",
                PlatformUserId = "u1",
                DisplayName = "Viewer1",
                VotedAtUtc = t0,
                UpdatedAtUtc = t0,
            });
            _ = await rawDb.SaveChangesAsync(ct);

            _ = rawDb.WorkspacePollVotes.Add(new WorkspacePollVote
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PollId = pollAId,
                OptionId = optA1Id,
                ViewerProfileId = viewerId,
                PlatformId = "discord",
                PlatformUserId = "d1",
                DisplayName = "Viewer1",
                VotedAtUtc = t0,
                UpdatedAtUtc = t0,
            });
            Func<Task> duplicateVoteAct = async () => _ = await rawDb.SaveChangesAsync(ct).ConfigureAwait(false);
            _ = await duplicateVoteAct.Should().ThrowAsync<DbUpdateException>();
        }

        // ReplaceViewerVotesAsync atomically swaps selections.
        await store.ReplaceViewerVotesAsync(
            pollAId,
            viewerId,
            "twitch",
            "u1",
            [
                new WorkspacePollVote
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PollId = pollAId,
                    OptionId = optA2Id,
                    ViewerProfileId = viewerId,
                    PlatformId = "twitch",
                    PlatformUserId = "u1",
                    DisplayName = "Viewer1",
                    VotedAtUtc = t0,
                    UpdatedAtUtc = t0.AddSeconds(30),
                },
            ],
            ct);

        WorkspacePoll? afterReplace = await store.GetByIdAsync(workspaceId, pollAId, includeDetails: true, ct);
        _ = afterReplace!.Votes.Should().ContainSingle(v => v.OptionId == optA2Id);

        // HasActiveVoteAsync detects active votes by ViewerProfileId and platform identity.
        _ = (await store.HasActiveVoteAsync(workspaceId, viewerId, null, null, ct)).Should().BeTrue();
        _ = (await store.HasActiveVoteAsync(workspaceId, Guid.Empty, "twitch", "u1", ct)).Should().BeTrue();
        _ = (await store.HasActiveVoteAsync(workspaceId, Guid.NewGuid(), "twitch", "unknown", ct)).Should().BeFalse();

        // Due timer query detects warning window and expiration on SQLite cleanly.
        _ = (await store.GetOpenPollsWithDueTimersAsync(t0.AddMinutes(1), ct)).Should().BeEmpty();
        _ = (await store.GetOpenPollsWithDueTimersAsync(t0.AddMinutes(4).AddSeconds(30), ct)).Should().ContainSingle(p => p.Id == pollAId);
        _ = (await store.GetOpenPollsWithDueTimersAsync(t0.AddMinutes(5), ct)).Should().ContainSingle(p => p.Id == pollAId);

        // ResetVotesAsync clears votes without removing options.
        WorkspacePoll? afterReset = await store.ResetVotesAsync(workspaceId, pollAId, t0.AddMinutes(6), ct);
        _ = afterReset!.Votes.Should().BeEmpty();
        _ = afterReset.Options.Should().HaveCount(2);

        // Re-add a vote, then verify DeletePollAsync cascade-deletes options and votes cleanly.
        await store.ReplaceViewerVotesAsync(
            pollAId,
            viewerId,
            "twitch",
            "u1",
            [
                new WorkspacePollVote
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PollId = pollAId,
                    OptionId = optA1Id,
                    ViewerProfileId = viewerId,
                    PlatformId = "twitch",
                    PlatformUserId = "u1",
                    DisplayName = "Viewer1",
                    VotedAtUtc = t0,
                    UpdatedAtUtc = t0,
                },
            ],
            ct);

        _ = (await store.DeletePollAsync(workspaceId, pollAId, ct)).Should().BeTrue();
        _ = (await store.DeletePollAsync(workspaceId, pollAId, ct)).Should().BeFalse();

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        _ = (await verifyDb.WorkspacePolls.CountAsync(p => p.Id == pollAId, ct)).Should().Be(0);
        _ = (await verifyDb.WorkspacePollOptions.CountAsync(o => o.PollId == pollAId, ct)).Should().Be(0);
        _ = (await verifyDb.WorkspacePollVotes.CountAsync(v => v.PollId == pollAId, ct)).Should().Be(0);
    }

    #endregion

    #region AddStreamActionsDatabase

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsDatabase"/> registers
    /// <see cref="IPollStore"/> as a singleton backed by <see cref="PollStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsDatabase_RegistersPollStoreAsSingleton()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Database:Provider"] = "Sqlite",
                ["Bootstrap:Database:ConnectionString"] = "Data Source=:memory:",
            })
            .Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddDataProtection();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsDatabase(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        IPollStore pollStore = provider.GetRequiredService<IPollStore>();

        _ = pollStore.Should().BeOfType<PollStore>();
        _ = provider.GetRequiredService<IPollStore>().Should().BeSameAs(pollStore);
    }

    #endregion
}
