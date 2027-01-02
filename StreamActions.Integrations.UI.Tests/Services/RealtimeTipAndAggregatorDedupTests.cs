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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Daemon.Services;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.Streamlabs;
using StreamActions.Integrations.UI.Plugins;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Services;

/// <summary>
/// Unit and offline Kestrel integration tests for <see cref="WorkspaceAggregatorDeduplicationService"/>,
/// <see cref="RealtimeTipNormalizationService"/>, and <see cref="SharedStreamlabsSocketManager"/>.
/// </summary>
public sealed class RealtimeTipAndAggregatorDedupTests
{
    /// <summary>
    /// Minimal in-memory <see cref="IWorkspacePlatformRegistry"/> double tracking enabled native platform attachments.
    /// </summary>
    private sealed class InMemoryWorkspacePlatformRegistry : IWorkspacePlatformRegistry
    {
        /// <summary>
        /// Registered workspace platform attachments.
        /// </summary>
        private readonly ConcurrentBag<WorkspacePlatformAttachment> _attachments = [];

        /// <summary>
        /// Adds a platform attachment for the specified workspace and platform.
        /// </summary>
        /// <param name="workspaceId">The workspace identifier.</param>
        /// <param name="platformId">The lowercase platform identifier.</param>
        public void EnablePlatform(Guid workspaceId, string platformId) =>
            this._attachments.Add(new(workspaceId, platformId, PlatformRole.Primary, $"chan-{platformId}"));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatformAttachment>> GetAttachmentsForPlatformAsync(
            string platformId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatformAttachment>>(
                [.. this._attachments.Where(a => string.Equals(a.PlatformId, platformId, StringComparison.OrdinalIgnoreCase))]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformAttachment?> FindWorkspaceByChannelAsync(
            string platformId,
            string platformChannelId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformAttachment?>(null);

        /// <inheritdoc/>
        public ValueTask UpsertPlatformAttachmentAsync(
            Guid workspaceId,
            string platformId,
            PlatformRole role,
            string platformChannelId,
            IReadOnlyDictionary<string, string>? extraSettings = null,
            CancellationToken cancellationToken = default)
        {
            this._attachments.Add(new(workspaceId, platformId, role, platformChannelId, extraSettings));
            return ValueTask.CompletedTask;
        }
    }

    #region WorkspaceAggregatorDeduplicationService

    /// <summary>
    /// Verifies that relayed Twitch and YouTube events from Streamlabs and StreamElements are suppressed by default
    /// when native platform adapters are enabled, while first-party tip/charity events remain allowed.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ShouldProcessStreamlabsEventAsync")]
    public async Task AggregatorDeduplication_WhenNativeAdaptersEnabled_SuppressesRelayedEventsByDefaultAndAllowsFirstParty()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kvStore = new();
        InMemoryWorkspacePlatformRegistry registry = new();
        registry.EnablePlatform(workspaceId, "twitch");
        registry.EnablePlatform(workspaceId, "youtube");

        WorkspaceAggregatorDeduplicationService service = new(kvStore, registry);

        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, null, ct)).Should().BeTrue();
        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, "streamlabs", ct)).Should().BeTrue();
        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, "streamlabscharity", ct)).Should().BeTrue();
        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, "twitch_account", ct)).Should().BeFalse();
        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, "youtube_account", ct)).Should().BeFalse();

        _ = (await service.ShouldProcessStreamElementsEventAsync(workspaceId, "streamelements", ct)).Should().BeTrue();
        _ = (await service.ShouldProcessStreamElementsEventAsync(workspaceId, "twitch", ct)).Should().BeFalse();
        _ = (await service.ShouldProcessStreamElementsEventAsync(workspaceId, "youtube", ct)).Should().BeFalse();
    }

    /// <summary>
    /// Verifies that explicit per-workspace opt-out toggles stored in <c>integrations_settings/aggregator_dedup/config</c>
    /// re-enable relayed Twitch or YouTube events even when native adapters are enabled.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "SetConfigAsync")]
    public async Task AggregatorDeduplication_WhenOptOutTogglesEnabled_AllowsRelayedEventsAndPersistsConfig()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kvStore = new();
        InMemoryWorkspacePlatformRegistry registry = new();
        registry.EnablePlatform(workspaceId, "twitch");
        registry.EnablePlatform(workspaceId, "youtube");

        WorkspaceAggregatorDeduplicationService service = new(kvStore, registry);
        await service.SetConfigAsync(
            workspaceId,
            new()
            {
                AllowRelayedTwitchEvents = true,
                AllowRelayedYouTubeEvents = false
            },
            ct);

        string? stored = await kvStore.GetStringAsync(
            workspaceId,
            WorkspaceAggregatorDeduplicationService.TableName,
            WorkspaceAggregatorDeduplicationService.SectionName,
            WorkspaceAggregatorDeduplicationService.VariableName,
            null,
            ct);
        _ = stored.Should().NotBeNullOrWhiteSpace();

        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, "twitch_account", ct)).Should().BeTrue();
        _ = (await service.ShouldProcessStreamlabsEventAsync(workspaceId, "youtube_account", ct)).Should().BeFalse();
        _ = (await service.ShouldProcessStreamElementsEventAsync(workspaceId, "twitch", ct)).Should().BeTrue();
        _ = (await service.ShouldProcessStreamElementsEventAsync(workspaceId, "youtube", ct)).Should().BeFalse();
    }

    #endregion WorkspaceAggregatorDeduplicationService

    #region RealtimeTipNormalizationService

    /// <summary>
    /// Verifies normalization and coordinator dispatch for Streamlabs tips, Streamlabs Charity donations,
    /// StreamElements tip/merch/charityCampaignDonation, TipeeeStream tips, and relayed event suppression/opt-out.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ProcessStreamElementsActivityAsync")]
    public async Task RealtimeTipNormalizationService_NormalizesAllProvidersAndAppliesDedupBeforeDispatch()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        DateTimeOffset fixedUtc = new(2026, 7, 10, 18, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(fixedUtc);
        InMemoryWorkspaceKeyValueStore kvStore = new();
        InMemoryWorkspacePlatformRegistry registry = new();
        registry.EnablePlatform(workspaceId, "twitch");

        WorkspaceAggregatorDeduplicationService dedupService = new(kvStore, registry);
        RecordingPlatformEventCoordinator coordinator = new();
        RealtimeTipNormalizationService service = new(dedupService, coordinator, timeProvider);

        _ = await service.ProcessStreamlabsDonationAsync(
            workspaceId,
            new() { Id = "sl-1", Name = "Alice", Amount = 15.5m, Currency = "usd", FormattedAmount = "$15.50", Message = "gg", IsTest = false },
            cancellationToken: ct);

        _ = await service.ProcessStreamlabsCharityDonationAsync(
            workspaceId,
            new() { CharityDonationId = "ch-1", From = "Bob", ToName = "Charity Org", CampaignId = "camp-7", Amount = 50m, Currency = "EUR", IsTest = true },
            cancellationToken: ct);

        // Suppressed by default because native Twitch adapter is enabled
        PlatformEventProcessingResult suppressedSl = await service.ProcessStreamlabsRelayedEventAsync(
            workspaceId,
            new() { For = "twitch_account", Type = "subscription", RawMessageJson = "{\"name\":\"sub\"}" },
            cancellationToken: ct);
        PlatformEventProcessingResult suppressedSe = await service.ProcessStreamElementsActivityAsync(
            workspaceId,
            new() { Id = "se-relayed", Provider = "twitch", Type = "tip", Amount = 5m, Currency = "USD" },
            cancellationToken: ct);

        _ = suppressedSl.Accepted.Should().BeFalse();
        _ = suppressedSl.WasDropped.Should().BeTrue();
        _ = suppressedSl.Reason.Should().Be(RealtimeTipNormalizationService.SuppressedByAggregatorDedupReason);
        _ = suppressedSe.Accepted.Should().BeFalse();
        _ = suppressedSe.WasDropped.Should().BeTrue();

        _ = await service.ProcessStreamElementsActivityAsync(
            workspaceId,
            new() { Id = "se-tip", Provider = "streamelements", Type = "tip", Username = "carol", Amount = 20m, Currency = "USD", Message = "nice" },
            cancellationToken: ct);
        _ = await service.ProcessStreamElementsActivityAsync(
            workspaceId,
            new() { Id = "se-merch", Provider = "streamelements", Type = "merch", Username = "dave", ItemName = "Beanie", Amount = 30m, Currency = "USD" },
            cancellationToken: ct);
        _ = await service.ProcessStreamElementsActivityAsync(
            workspaceId,
            new() { Id = "se-charity", Provider = "streamelements", Type = "charityCampaignDonation", Username = "eve", CharityName = "Save The Reef", Amount = 100m, Currency = "GBP" },
            cancellationToken: ct);
        _ = await service.ProcessTipeeeStreamDonationAsync(
            workspaceId,
            new() { Id = "ts-1", Username = "frank", Amount = 12m, Currency = "EUR", FormattedAmount = "€12.00", Message = "merci" },
            cancellationToken: ct);

        // Enable Twitch opt-out and verify relayed event now reaches coordinator
        await dedupService.SetConfigAsync(workspaceId, new() { AllowRelayedTwitchEvents = true }, ct);
        PlatformEventProcessingResult allowedRelayed = await service.ProcessStreamlabsRelayedEventAsync(
            workspaceId,
            new() { For = "twitch_account", Type = "subscription", RawMessageJson = "{\"name\":\"sub\"}" },
            cancellationToken: ct);
        _ = allowedRelayed.Accepted.Should().BeTrue();

        IReadOnlyList<NormalizedPlatformEvent> events = coordinator.Events;
        _ = events.Should().HaveCount(7);

        _ = events[0].PlatformId.Should().Be(IntegrationProviderIds.Streamlabs);
        _ = events[0].EventType.Should().Be("tip");
        _ = events[0].Metadata.Should().Contain("provider", IntegrationProviderIds.Streamlabs)
            .And.Contain("amount", "15.5")
            .And.Contain("currency", "USD")
            .And.Contain("formattedAmount", "$15.50")
            .And.Contain("donorName", "Alice")
            .And.Contain("isTest", "false");

        _ = events[1].PlatformId.Should().Be(IntegrationProviderIds.StreamlabsCharity);
        _ = events[1].EventType.Should().Be("charity");
        _ = events[1].Metadata.Should().Contain("provider", IntegrationProviderIds.StreamlabsCharity)
            .And.Contain("charityName", "Charity Org")
            .And.Contain("campaignId", "camp-7")
            .And.Contain("isTest", "true");

        _ = events[2].PlatformId.Should().Be(IntegrationProviderIds.StreamElements);
        _ = events[2].EventType.Should().Be("tip");

        _ = events[3].PlatformId.Should().Be(IntegrationProviderIds.StreamElements);
        _ = events[3].EventType.Should().Be("merch");
        _ = events[3].Metadata.Should().Contain("itemName", "Beanie");

        _ = events[4].PlatformId.Should().Be(IntegrationProviderIds.StreamElements);
        _ = events[4].EventType.Should().Be("charity");
        _ = events[4].Metadata.Should().Contain("charityName", "Save The Reef");

        _ = events[5].PlatformId.Should().Be(IntegrationProviderIds.TipeeeStream);
        _ = events[5].EventType.Should().Be("tip");
        _ = events[5].Metadata.Should().Contain("formattedAmount", "€12.00");

        _ = events[6].PlatformId.Should().Be(IntegrationProviderIds.Streamlabs);
        _ = events[6].EventType.Should().Be("subscription");
        _ = events[6].Metadata.Should().Contain("provider", "twitch_account")
            .And.Contain("relayed", "true");
    }

    #endregion RealtimeTipNormalizationService

    #region SharedStreamlabsSocketManager

    /// <summary>
    /// Verifies that enabling both Streamlabs (Tips) and Streamlabs Charity with the same workspace socket token
    /// opens only one WebSocket connection, exposes <c>IsSharedWithCharity == true</c>, routes events without duplication,
    /// and tears down the socket only after the final lease is disposed.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "AcquireAsync")]
    public async Task SharedStreamlabsSocketManager_ReusesSingleConnectionAndExposesSharedDiagnostics()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        int serverConnections = 0;
        TaskCompletionSource leasesAcquired = new(TaskCreationOptions.RunContinuationsAsynchronously);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map("/", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            int conn = Interlocked.Increment(ref serverConnections);
            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, $"0{{\"sid\":\"shared-{conn}\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}}", ct);
            await SendTextAsync(webSocket, "40", ct);

            await leasesAcquired.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"streamlabs\",\"type\":\"donation\",\"message\":[{\"id\":\"d-shared\",\"name\":\"Tipper\",\"amount\":\"10.00\",\"currency\":\"USD\"}]}]",
                ct);
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"streamlabscharity\",\"type\":\"streamlabscharitydonation\",\"message\":{\"charity_donation_id\":\"c-shared\",\"from\":\"Helper\",\"to_name\":\"Food Bank\",\"amount\":25,\"currency\":\"USD\"}}]",
                ct);

            byte[] buffer = new byte[1024];
            while (webSocket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        });

        await app.StartAsync(ct);
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        Uri httpUri = new(addresses.Addresses.Single());
        Uri socketUri = new($"ws://{httpUri.Host}:{httpUri.Port}/");

        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceAggregatorDeduplicationService dedupService = new(kvStore);
        RecordingPlatformEventCoordinator coordinator = new();
        RealtimeTipNormalizationService normalizationService = new(dedupService, coordinator);

        await using SharedStreamlabsSocketManager manager = new(
            normalizationService,
            clientFactory: () => new StreamlabsSocketClient(socketUri));

        SharedStreamlabsSocketLease tipsLease;
        SharedStreamlabsSocketLease charityLease;
        try
        {
            tipsLease = await manager.AcquireAsync(workspaceId, "shared-token-1", enableTips: true, enableCharity: false, ct);
            charityLease = await manager.AcquireAsync(workspaceId, "shared-token-1", enableTips: false, enableCharity: true, ct);
            _ = leasesAcquired.TrySetResult();
        }
        finally
        {
            _ = leasesAcquired.TrySetCanceled(ct);
        }

        _ = serverConnections.Should().Be(1);
        _ = charityLease.Client.Should().BeSameAs(tipsLease.Client);

        StreamlabsSocketConnectionDiagnostics? sharedDiagnostics = await tipsLease.GetDiagnosticsAsync(ct);
        _ = sharedDiagnostics.Should().NotBeNull();
        _ = sharedDiagnostics!.IsConnected.Should().BeTrue();
        _ = sharedDiagnostics.TipsEnabled.Should().BeTrue();
        _ = sharedDiagnostics.CharityEnabled.Should().BeTrue();
        _ = sharedDiagnostics.IsSharedWithCharity.Should().BeTrue();
        _ = sharedDiagnostics.RefCount.Should().Be(2);

        // Wait until both donation and charity donation are processed through the shared socket
        await WaitUntilAsync(() => coordinator.Events.Count >= 2, TimeSpan.FromSeconds(5), ct);
        _ = coordinator.Events.Select(static e => e.EventType).Should().BeEquivalentTo(["tip", "charity"]);

        // Releasing tips lease keeps socket open for charity lease
        await tipsLease.DisposeAsync();
        StreamlabsSocketConnectionDiagnostics? afterTipsRelease = await charityLease.GetDiagnosticsAsync(ct);
        _ = afterTipsRelease.Should().NotBeNull();
        _ = afterTipsRelease!.IsConnected.Should().BeTrue();
        _ = afterTipsRelease.IsSharedWithCharity.Should().BeFalse();
        _ = afterTipsRelease.RefCount.Should().Be(1);

        // Releasing final lease closes and removes socket
        await charityLease.DisposeAsync();
        IReadOnlyList<StreamlabsSocketConnectionDiagnostics> remaining = await manager.GetDiagnosticsAsync(workspaceId, ct);
        _ = remaining.Should().BeEmpty();

        await app.StopAsync(ct);
    }

    /// <summary>
    /// Verifies that a Streamlabs donation frame sent immediately after the Engine.IO open and Socket.IO connect
    /// packets (before <see cref="SharedStreamlabsSocketManager.AcquireAsync"/> returns) is delivered and not dropped.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "AcquireAsync")]
    public async Task SharedStreamlabsSocketManager_WhenDonationSentImmediatelyAfterOpen_DeliversEventWithoutDropping()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        TaskCompletionSource serverSentDonation = new(TaskCreationOptions.RunContinuationsAsynchronously);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.UseWebSockets();
        _ = app.Map("/", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await SendTextAsync(webSocket, "0{\"sid\":\"early-1\",\"pingInterval\":60000,\"pingTimeout\":5000,\"upgrades\":[]}", ct);
            await SendTextAsync(webSocket, "40", ct);
            await SendTextAsync(
                webSocket,
                "42[\"event\",{\"for\":\"streamlabs\",\"type\":\"donation\",\"message\":[{\"id\":\"d-early\",\"name\":\"EarlyTipper\",\"amount\":\"5.00\",\"currency\":\"USD\"}]}]",
                ct);
            _ = serverSentDonation.TrySetResult();

            byte[] buffer = new byte[1024];
            while (webSocket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        });

        await app.StartAsync(ct);
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        Uri httpUri = new(addresses.Addresses.Single());
        Uri socketUri = new($"ws://{httpUri.Host}:{httpUri.Port}/");

        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceAggregatorDeduplicationService dedupService = new(kvStore);
        RecordingPlatformEventCoordinator coordinator = new();
        RealtimeTipNormalizationService normalizationService = new(dedupService, coordinator);

        await using SharedStreamlabsSocketManager manager = new(
            normalizationService,
            clientFactory: () => new StreamlabsSocketClient(socketUri));

        await using SharedStreamlabsSocketLease tipsLease = await manager.AcquireAsync(
            workspaceId,
            "early-token-1",
            enableTips: true,
            enableCharity: false,
            ct);

        await serverSentDonation.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await WaitUntilAsync(() => coordinator.Events.Count >= 1, TimeSpan.FromSeconds(5), ct);

        _ = coordinator.Events.Should().ContainSingle()
            .Which.EventType.Should().Be("tip");

        await app.StopAsync(ct);
    }

    #endregion SharedStreamlabsSocketManager

    #region DependencyInjection

    /// <summary>
    /// Verifies that <see cref="IntegrationsPluginStartup"/> registers deduplication, normalization, and shared socket manager services.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task IntegrationsPluginStartup_RegistersRealtimeTipAndDedupServices()
    {
        ServiceCollection services = [];
        _ = services.AddLogging();
        _ = services.AddHybridCache();
        _ = services.AddSingleton<IEventBus, InMemoryEventBus>();
        _ = services.AddSingleton<StreamActions.Abstractions.Permissions.IPermissionRegistry, PermissionRegistry>();
        _ = services.AddSingleton<IWorkspaceKeyValueStore>(static _ => new InMemoryWorkspaceKeyValueStore());

        BootstrapOptions bootstrapOptions = new()
        {
            Paths = new PathBootstrapOptions
            {
                DataDir = Path.Combine(Path.GetTempPath(), $"sa-int-tips-{Guid.NewGuid():N}")
            }
        };

        _ = PluginStartupHost.DiscoverAndConfigure(
            services,
            [typeof(IntegrationsPluginStartup).Assembly],
            bootstrapOptions);

        await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        _ = provider.GetRequiredService<IWorkspaceAggregatorDeduplicationService>()
            .Should().BeOfType<WorkspaceAggregatorDeduplicationService>();
        _ = provider.GetRequiredService<IRealtimeTipNormalizationService>()
            .Should().BeOfType<RealtimeTipNormalizationService>();
        _ = provider.GetRequiredService<SharedStreamlabsSocketManager>()
            .Should().NotBeNull();
    }

    #endregion DependencyInjection

    private static ValueTask SendTextAsync(WebSocket webSocket, string text, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return webSocket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for shared Streamlabs socket events.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken);
        }
    }
}
