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
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using Xunit;

namespace StreamActions.Core.Tests.Cluster;

/// <summary>
/// Unit tests for <see cref="PlatformShardCoordinatorHostedService"/> and <see cref="InstanceSettingsPlatformShardingSettingsProvider"/>.
/// </summary>
public sealed class PlatformShardCoordinatorHostedServiceTests
{
    #region StartAsync
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task StartAsyncReconcilesOnStartupAndSettingsChangedAndDrainsOnStopping()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        BootstrapOptions options = new()
        {
            Node = new NodeBootstrapOptions
            {
                InstanceId = "source-1",
                Mode = NodeMode.Source,
                LeaseDurationSeconds = 15,
                LeaseRenewIntervalSeconds = 60,
            },
        };

        InMemoryClusterLeaseStore clusterStore = new();
        await clusterStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "source-1",
            Mode = NodeMode.Source,
            LastHeartbeatUtc = now,
        }, ct);

        DefaultNodeTopology topology = new(options.Node);
        NodeLifecycleState lifecycleState = new(timeProvider);
        InMemoryPlatformShardLeaseStore shardLeaseStore = new(clusterStore, topology, Options.Create(options), timeProvider);
        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            PlatformShardingWorkspaceThreshold = 4,
            PublicWebhookBaseUrl = "https://hooks.example.com",
        });

        TaskCompletionSource secondReconcile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingParticipant twitch = new("twitch", loadScore: 2.5d, reconcileCallback: count =>
        {
            if (count >= 2)
            {
                _ = secondReconcile.TrySetResult();
            }
        });
        RecordingParticipant failing = new("failing", loadScore: 0.0d, throwOnReconcile: true, throwOnDrain: true);

        using PlatformShardCoordinatorHostedService coordinator = new(
            [twitch, failing],
            shardLeaseStore,
            topology,
            lifecycleState,
            Options.Create(options),
            settingsService,
            timeProvider);

        await coordinator.StartAsync(ct);
        try
        {
            _ = twitch.ReconcileCount.Should().Be(1);
            _ = twitch.LastContext.Should().NotBeNull();
            _ = twitch.LastContext!.CurrentInstanceId.Should().Be("source-1");
            _ = twitch.LastContext.IsSourceLeader.Should().BeTrue();
            _ = twitch.LastContext.WorkspaceThreshold.Should().Be(4);
            _ = twitch.LastContext.PublicWebhookBaseUrl.Should().Be("https://hooks.example.com");

            await settingsService.UpdateAsync(new InstanceSettings
            {
                PlatformShardingWorkspaceThreshold = 8,
                PublicWebhookBaseUrl = "https://new-hooks.example.com",
            }, ct);

            await secondReconcile.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = twitch.LastContext!.WorkspaceThreshold.Should().Be(8);
            _ = twitch.LastContext.PublicWebhookBaseUrl.Should().Be("https://new-hooks.example.com");

            coordinator.ReportOwnedShards("Twitch", new Dictionary<PlatformShardTransportKind, int>
            {
                [PlatformShardTransportKind.WebSocket] = 2,
                [PlatformShardTransportKind.Webhook] = 1,
            });
            coordinator.RecordReassignments(3);

            PlatformShardMetricsSnapshot snapshot = coordinator.GetSnapshot();
            _ = snapshot.TotalReconciliations.Should().BeGreaterThanOrEqualTo(2);
            _ = snapshot.TotalReconcileErrors.Should().BeGreaterThanOrEqualTo(2);
            _ = snapshot.TotalReassignments.Should().Be(3);
            _ = snapshot.OwnedShardsByPlatformAndTransport.Should().Contain(("twitch", PlatformShardTransportKind.WebSocket), 2);
            _ = snapshot.OwnedShardsByPlatformAndTransport.Should().Contain(("twitch", PlatformShardTransportKind.Webhook), 1);
            _ = snapshot.LastReconciledAtUtc.Should().Be(now);

            await coordinator.StoppingAsync(ct);
            _ = lifecycleState.IsDraining.Should().BeTrue();
            _ = twitch.DrainCount.Should().Be(1);
            _ = failing.DrainCount.Should().Be(1);
        }
        finally
        {
            await coordinator.StopAsync(ct);
        }
    }
    #endregion

    #region ComputeAggregateLoadScoreAsync
    [Fact]
    [Trait("Member", "ComputeAggregateLoadScoreAsync")]
    public async Task ComputeAggregateLoadScoreAsyncSumsFinitePositiveScoresAndIsolatesFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        BootstrapOptions options = new()
        {
            Node = new NodeBootstrapOptions { InstanceId = "source-1", Mode = NodeMode.Source },
        };
        InMemoryClusterLeaseStore clusterStore = new();
        DefaultNodeTopology topology = new(options.Node);
        InMemoryPlatformShardLeaseStore shardLeaseStore = new(clusterStore, topology, Options.Create(options));

        using PlatformShardCoordinatorHostedService coordinator = new(
            [
                new RecordingParticipant("twitch", 1.5d),
                new RecordingParticipant("discord", 2.25d),
                new RecordingParticipant("negative", -5.0d),
                new RecordingParticipant("nan", double.NaN),
                new RecordingParticipant("broken", 0.0d, throwOnLoadScore: true),
            ],
            shardLeaseStore,
            topology,
            new NodeLifecycleState(),
            Options.Create(options));

        double total = await coordinator.ComputeAggregateLoadScoreAsync(ct);
        _ = total.Should().BeApproximately(3.75d, 0.0001d);
        _ = coordinator.GetSnapshot().LastLoadScore.Should().BeApproximately(3.75d, 0.0001d);
    }
    #endregion

    #region GetSettingsAsync
    /// <summary>
    /// Verifies that <see cref="InstanceSettingsPlatformShardingSettingsProvider.GetSettingsAsync"/> returns defaults when no settings service is supplied.
    /// </summary>
    [Fact]
    [Trait("Member", "GetSettingsAsync")]
    public async Task GetSettingsAsyncWithoutInstanceSettingsServiceReturnsDefaults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InstanceSettingsPlatformShardingSettingsProvider provider = new();

        PlatformShardingSettings settings = await provider.GetSettingsAsync(ct);

        _ = settings.Should().Be(new PlatformShardingSettings(null, 2, "Auto"));
    }

    /// <summary>
    /// Verifies that <see cref="InstanceSettingsPlatformShardingSettingsProvider"/> normalizes values, forwards change notifications, and unsubscribes on disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "GetSettingsAsync")]
    public async Task GetSettingsAsyncWithInstanceSettingsServiceNormalizesSettingsAndForwardsChangesUntilDisposed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            PublicWebhookBaseUrl = "  https://hooks.example.com/  ",
            PlatformShardingWorkspaceThreshold = 6,
            TwitchEventSubTransportMode = "  ConduitWebhook  ",
        });

        using InstanceSettingsPlatformShardingSettingsProvider provider = new(settingsService);
        int changeCount = 0;
        provider.SettingsChanged += (_, _) => changeCount++;

        PlatformShardingSettings initial = await provider.GetSettingsAsync(ct);
        _ = initial.Should().Be(new PlatformShardingSettings("https://hooks.example.com", 6, "ConduitWebhook"));

        await settingsService.UpdateAsync(new InstanceSettings
        {
            PublicWebhookBaseUrl = "   ",
            PlatformShardingWorkspaceThreshold = 0,
            TwitchEventSubTransportMode = " ",
        }, ct);

        _ = changeCount.Should().Be(1);
        PlatformShardingSettings updated = await provider.GetSettingsAsync(ct);
        _ = updated.Should().Be(new PlatformShardingSettings(null, 2, "Auto"));

        provider.Dispose();
        await settingsService.UpdateAsync(new InstanceSettings
        {
            PublicWebhookBaseUrl = "https://after-dispose.example.com",
            PlatformShardingWorkspaceThreshold = 5,
            TwitchEventSubTransportMode = "WebSocket",
        }, ct);

        _ = changeCount.Should().Be(1);
    }
    #endregion

    /// <summary>
    /// Configurable <see cref="IPlatformShardParticipant"/> test double.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="loadScore">The load score returned by <see cref="GetCurrentLoadScoreAsync"/>.</param>
    /// <param name="throwOnReconcile">Whether reconciliation throws an exception.</param>
    /// <param name="throwOnDrain">Whether drain preparation throws an exception.</param>
    /// <param name="throwOnLoadScore">Whether load score reporting throws an exception.</param>
    /// <param name="reconcileCallback">Optional callback invoked after incrementing <see cref="ReconcileCount"/>.</param>
    private sealed class RecordingParticipant(
        string platformId,
        double loadScore,
        bool throwOnReconcile = false,
        bool throwOnDrain = false,
        bool throwOnLoadScore = false,
        Action<int>? reconcileCallback = null) : IPlatformShardParticipant
    {
        /// <summary>
        /// Tracks the total number of reconciliation invocations.
        /// </summary>
        private int _reconcileCount;

        /// <summary>
        /// Tracks the total number of drain preparation invocations.
        /// </summary>
        private int _drainCount;

        /// <inheritdoc/>
        public string PlatformId => platformId;

        /// <inheritdoc/>
        public bool SupportsDynamicShardScaling => true;

        /// <summary>
        /// Gets the number of times <see cref="ReconcileShardsAsync"/> was invoked.
        /// </summary>
        public int ReconcileCount => Volatile.Read(ref this._reconcileCount);

        /// <summary>
        /// Gets the number of times <see cref="PrepareForDrainAsync"/> was invoked.
        /// </summary>
        public int DrainCount => Volatile.Read(ref this._drainCount);

        /// <summary>
        /// Gets the most recent reconciliation context passed to <see cref="ReconcileShardsAsync"/>.
        /// </summary>
        public PlatformShardReconcileContext? LastContext { get; private set; }

        /// <inheritdoc/>
        public ValueTask ReconcileShardsAsync(PlatformShardReconcileContext context, CancellationToken cancellationToken = default)
        {
            this.LastContext = context;
            int count = Interlocked.Increment(ref this._reconcileCount);
            reconcileCallback?.Invoke(count);
            return throwOnReconcile
                ? ValueTask.FromException(new InvalidOperationException("Simulated reconcile error."))
                : ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask PrepareForDrainAsync(CancellationToken cancellationToken = default)
        {
            _ = Interlocked.Increment(ref this._drainCount);
            return throwOnDrain
                ? ValueTask.FromException(new InvalidOperationException("Simulated drain error."))
                : ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default) =>
            throwOnLoadScore
                ? ValueTask.FromException<double>(new InvalidOperationException("Simulated load score error."))
                : ValueTask.FromResult(loadScore);
    }

    /// <summary>
    /// Minimal <see cref="IInstanceSettingsService"/> test double raising <see cref="SettingsChanged"/> on update.
    /// </summary>
    /// <param name="initial">The initial instance settings snapshot.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Current settings snapshot.
        /// </summary>
        private InstanceSettings _current = initial;

        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._current);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this._current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
        }
    }
}
