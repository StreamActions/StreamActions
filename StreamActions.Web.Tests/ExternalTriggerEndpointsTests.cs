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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Security;
using StreamActions.Core.Templates;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Security;
using System.Collections.Concurrent;
using System.Net;
using System.Threading.RateLimiting;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// Ephemeral Kestrel tests for <see cref="ExternalTriggerEndpoints"/> (<c>POST /api/v1/workspaces/{workspaceId}/triggers/{triggerSlug}</c>).
/// </summary>
public sealed class ExternalTriggerEndpointsTests
{
    #region MapExternalTriggerEndpoints

    [Fact]
    [Trait("Member", "MapExternalTriggerEndpoints")]
    public async Task ExternalTriggerEndpoint_EnforcesAuthScopesValidationAndExecutesSavedAndInlineTriggersAcrossAllDomains()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Kestrel Trigger Workspace",
            PrimaryPlatformId = "twitch",
        };

        InMemoryTokenStore tokenStore = new();
        VerifierTokenService tokenService = new(
            tokenStore,
            new StubWorkspaceStore(workspace),
            new StubInstanceSettingsService(new InstanceSettings()),
            fakeTime);

        VerifierTokenCreationResult invokeToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(workspaceId, "Trigger App", [VerifierTokenScopes.ApiTriggersInvoke]),
            ct);
        VerifierTokenCreationResult overlayToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(workspaceId, "Overlay Token", [VerifierTokenScopes.OverlayView]),
            ct);
        VerifierTokenCreationResult timerToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(workspaceId, "Timer Token", [VerifierTokenScopes.ApiTimersTrigger]),
            ct);
        VerifierTokenCreationResult expiringToken = await tokenService.CreateTokenAsync(
            new CreateVerifierTokenRequest(workspaceId, "Short Token", [VerifierTokenScopes.ApiTriggersInvoke], ExpiresAtUtc: fakeTime.GetUtcNow().AddMinutes(5)),
            ct);

        using KestrelTriggerRig rig = new(workspace, fakeTime);

        // Seed Action Block task, countdown timer, and saved trigger.
        WorkspaceActionBlockTask abTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "External Shout",
            IsEnabled = true,
            Blocks = [new SendMessageActionBlock("Hello from {var trigger_slug}")],
        }, ct);

        _ = await rig.TimerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Stream Timer", "stream-timer", InitialDurationSeconds: 600),
            ct);

        _ = await rig.TriggerStore.UpsertAsync(new WorkspaceExternalTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Saved Counter Trigger",
            TriggerSlug = "saved-counter",
            ActionType = ExternalTriggerActionType.Counter,
            ConfigJson = "{\"action\":\"increment\",\"counterName\":\"wins\",\"delta\":2}",
            IsEnabled = true,
        }, ct);

        _ = await rig.TriggerStore.UpsertAsync(new WorkspaceExternalTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Disabled Trigger",
            TriggerSlug = "disabled-trigger",
            ActionType = ExternalTriggerActionType.Counter,
            ConfigJson = "{\"action\":\"increment\",\"counterName\":\"wins\"}",
            IsEnabled = false,
        }, ct);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = builder.Services.AddSingleton<IExternalTriggerService>(rig.ExternalTriggerService);
        _ = builder.Services.AddRateLimiter(static options =>
            _ = options.AddPolicy(RateLimitPolicyNames.ApiVerifier, static _ => RateLimitPartition.GetNoLimiter("test")));

        await using WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapExternalTriggerEndpoints();
        await app.StartAsync(ct);

        string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using HttpClient client = new() { BaseAddress = new Uri(baseUrl) };

        // 1. Missing token -> 401.
        using HttpResponseMessage missingResp = await client.PostAsJsonAsync(
            $"/api/v1/workspaces/{workspaceId}/triggers/saved-counter",
            new { },
            ct);
        _ = missingResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Wrong scope (overlay:view & api:timers:trigger) -> 403.
        using HttpResponseMessage overlayScopeResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/saved-counter",
            overlayToken.RawToken,
            new { },
            ct);
        _ = overlayScopeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpResponseMessage timerScopeResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/saved-counter",
            timerToken.RawToken,
            new { },
            ct);
        _ = timerScopeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Bad duration & bad action -> 400.
        using HttpResponseMessage badDurResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/inline-q",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "pause", duration = "not-a-duration" },
            ct);
        _ = badDurResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpResponseMessage badActionResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/inline-q",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "nuke_everything" },
            ct);
        _ = badActionResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Unknown trigger without inline actionType -> 404.
        using HttpResponseMessage unknownResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/does-not-exist",
            invokeToken.RawToken,
            new { },
            ct);
        _ = unknownResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 5. Disabled saved trigger -> 409.
        using HttpResponseMessage disabledResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/disabled-trigger",
            invokeToken.RawToken,
            new { },
            ct);
        _ = disabledResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 6. Saved Counter trigger (200) and inline request override (200).
        using HttpResponseMessage savedCounterResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/saved-counter",
            invokeToken.RawToken,
            new { },
            ct);
        _ = savedCounterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument? savedCounterJson = await savedCounterResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = savedCounterJson!.RootElement.GetProperty("data").GetProperty("currentValue").GetInt64().Should().Be(2);

        using HttpResponseMessage inlineCounterResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/saved-counter",
            invokeToken.RawToken,
            new { delta = 5 },
            ct);
        _ = inlineCounterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument? inlineCounterJson = await inlineCounterResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = inlineCounterJson!.RootElement.GetProperty("data").GetProperty("currentValue").GetInt64().Should().Be(7);

        // 7. Inline ActionBlock trigger (200).
        using HttpResponseMessage abResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/deck-shout",
            invokeToken.RawToken,
            new { actionType = "ActionBlock", taskId = abTask.Id },
            ct);
        _ = abResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = rig.SentMessages.Should().ContainSingle(m => m.Message == "Hello from deck-shout");

        // 8. Inline CountdownTimer add with duration (200).
        using HttpResponseMessage timerResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/timer-boost",
            invokeToken.RawToken,
            new { actionType = "CountdownTimer", action = "add", timerSlug = "stream-timer", duration = "1m30s" },
            ct);
        _ = timerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument? timerJson = await timerResp.Content.ReadFromJsonAsync<JsonDocument>(ct);
        _ = timerJson!.RootElement.GetProperty("data").GetProperty("appliedDeltaSeconds").GetInt64().Should().Be(90);

        // 9. Inline Lockdown enable + disable (200).
        using HttpResponseMessage lockdownOnResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/panic-lock",
            invokeToken.RawToken,
            new { actionType = "Lockdown", action = "enable" },
            ct);
        _ = lockdownOnResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await rig.LockdownService.GetStatusAsync(workspaceId, ct)).IsActive.Should().BeTrue();

        using HttpResponseMessage lockdownOffResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/panic-unlock",
            invokeToken.RawToken,
            new { actionType = "Lockdown", action = "disable" },
            ct);
        _ = lockdownOffResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await rig.LockdownService.GetStatusAsync(workspaceId, ct)).IsActive.Should().BeFalse();

        // 10. All 7 AlertQueue actions over HTTP (pause, resume, toggle_pause, skip, clear_queue, play_next, mute).
        using HttpResponseMessage qPauseResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-pause",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "pause", channel = "kestrel_chan", duration = "3m" },
            ct);
        _ = qPauseResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "kestrel_chan", ct))
            .Should().HaveFlag(QueuePauseReason.Manual);

        fakeTime.Advance(TimeSpan.FromMinutes(3));
        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "kestrel_chan", ct))
            .Should().Be(QueuePauseReason.None);

        using HttpResponseMessage qToggleResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-toggle",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "toggle_pause" },
            ct);
        _ = qToggleResp.StatusCode.Should().Be(HttpStatusCode.OK);

        AnnouncementEnqueueResult queuedItem = await rig.QueueService.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "c1", "follow", OverlayMessage: "Queued Alert", OverlayDurationSeconds: 20),
            ct);
        _ = await rig.QueueService.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "c1", "follow", OverlayMessage: "Queued Alert 2", OverlayDurationSeconds: 20),
            ct);

        using HttpResponseMessage qPlayNextResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-next",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "play_next", itemId = queuedItem.ItemId },
            ct);
        _ = qPlayNextResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage qSkipResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-skip",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "skip" },
            ct);
        _ = qSkipResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage qClearResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-clear",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "clear_queue" },
            ct);
        _ = qClearResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage qResumeResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-resume",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "resume" },
            ct);
        _ = qResumeResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage qMuteResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/q-mute",
            invokeToken.RawToken,
            new { actionType = "AlertQueue", action = "mute", duration = "1m" },
            ct);
        _ = qMuteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await rig.QueueService.IsTtsMutedAsync(workspaceId, ct)).Should().BeTrue();

        // 11. Expired token -> 401 (advance FakeTimeProvider past 5-minute expiry).
        fakeTime.Advance(TimeSpan.FromMinutes(10));
        using HttpResponseMessage expiredResp = await PostWithBearerAsync(
            client,
            $"/api/v1/workspaces/{workspaceId}/triggers/saved-counter",
            expiringToken.RawToken,
            new { },
            ct);
        _ = expiredResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task<HttpResponseMessage> PostWithBearerAsync(
        HttpClient client,
        string url,
        string rawToken,
        object body,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage req = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rawToken);
        return await client.SendAsync(req, cancellationToken).ConfigureAwait(false);
    }

    #endregion

    #region TestInfrastructure

    private sealed class KestrelTriggerRig : IDisposable
    {
        private readonly ServiceProvider _serviceProvider;
        private readonly InMemoryEventBus _eventBus;
        private readonly ActionBlockTriggerDispatcher _triggerDispatcher;
        private readonly RecordingOutboundChatDispatcher _outboundDispatcher = new();

        public InMemoryExternalTriggerStore TriggerStore { get; } = new();
        public InMemoryActionBlockStore ActionBlockStore { get; } = new();
        public CountdownTimerService TimerService { get; }
        public LockdownService LockdownService { get; }
        public InMemoryAnnouncementQueueService QueueService { get; }
        public TimedAnnouncementQueueScheduler QueueScheduler { get; }
        public ExternalTriggerService ExternalTriggerService { get; }
        public List<OutboundChatMessage> SentMessages => this._outboundDispatcher.Messages;

        public KestrelTriggerRig(Workspace workspace, FakeTimeProvider fakeTime)
        {
            ServiceCollection services = new();
            _ = services.AddHybridCache();
            InMemoryPermissionStore permStore = new(workspace);
            _ = services.AddSingleton<IPermissionStore>(permStore);
            this._eventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            _ = services.AddSingleton<IEventBus>(this._eventBus);
            _ = services.AddSingleton<IPermissionRegistry, PermissionRegistry>();
            _ = services.AddSingleton<IPermissionService>(sp => new PermissionService(
                permStore,
                sp.GetRequiredService<IPermissionRegistry>(),
                sp.GetRequiredService<HybridCache>(),
                this._eventBus));
            this._serviceProvider = services.BuildServiceProvider();

            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            ActionBlockCatalog catalog = new(
                CoreActionBlockCatalogFactory.CreateDefaultActions(),
                CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
                [new CoreActionBlockPredicateProvider()]);
            RuntimeExecutionTracker tracker = new();

            ActionFlowRunner flowRunner = new(
                catalog: catalog,
                tagRegistry: tagRegistry,
                executionTracker: tracker,
                actionBlockStore: this.ActionBlockStore,
                outboundChatDispatcher: this._outboundDispatcher,
                scopeFactory: this._serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: fakeTime);

            this._triggerDispatcher = new(
                flowRunner: flowRunner,
                tagRegistry: tagRegistry,
                actionBlockStore: this.ActionBlockStore,
                scopeFactory: this._serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: fakeTime,
                catalog: catalog);

            CounterService counterService = new(new InMemoryCounterStore());
            this.TimerService = new CountdownTimerService(timeProvider: fakeTime);
            this.LockdownService = new LockdownService(new InMemoryModerationStore(), eventBus: this._eventBus, timeProvider: fakeTime);
            this.QueueService = new InMemoryAnnouncementQueueService(timeProvider: fakeTime, eventBus: this._eventBus);
            this.QueueScheduler = new TimedAnnouncementQueueScheduler(this.QueueService, fakeTime);

            this.ExternalTriggerService = new ExternalTriggerService(
                this.TriggerStore,
                flowRunner,
                this._triggerDispatcher,
                this.ActionBlockStore,
                counterService,
                this.TimerService,
                this.LockdownService,
                this.QueueService,
                this.QueueScheduler);
        }

        public void Dispose()
        {
            this._triggerDispatcher.Dispose();
            this.QueueScheduler.Dispose();
            this.TimerService.Dispose();
            this._eventBus.Dispose();
            this._serviceProvider.Dispose();
        }
    }

    private sealed class InMemoryTokenStore : IVerifierTokenStore
    {
        private readonly Dictionary<Guid, WorkspaceVerifierToken> _tokens = [];

        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            this._tokens[token.Id] = token;
            return ValueTask.FromResult(token);
        }

        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.TryGetValue(tokenId, out WorkspaceVerifierToken? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Values.FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal)));

        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Remove(tokenId));

        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([]);

        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newTokenHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);
    }

    private sealed class StubWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(workspaceId == workspace.Id ? workspace : null);

        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspaceToCreate, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class InMemoryExternalTriggerStore : IExternalTriggerStore
    {
        private readonly ConcurrentDictionary<Guid, WorkspaceExternalTrigger> _triggers = new();

        public ValueTask<WorkspaceExternalTrigger?> GetByIdAsync(Guid workspaceId, Guid triggerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.TryGetValue(triggerId, out WorkspaceExternalTrigger? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceExternalTrigger?> GetBySlugAsync(Guid workspaceId, string triggerSlug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.Values.FirstOrDefault(t =>
                t.WorkspaceId == workspaceId
                && string.Equals(t.TriggerSlug, triggerSlug.Trim(), StringComparison.OrdinalIgnoreCase)));

        public ValueTask<IReadOnlyList<WorkspaceExternalTrigger>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceExternalTrigger>>([.. this._triggers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceExternalTrigger> UpsertAsync(WorkspaceExternalTrigger trigger, CancellationToken cancellationToken = default)
        {
            this._triggers[trigger.Id] = trigger;
            return ValueTask.FromResult(trigger);
        }

        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid triggerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.TryRemove(triggerId, out _));
    }

    private sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockTask> _tasks = new();
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockProfile> _profiles = new();

        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this._tasks.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            this._tasks[task.Id] = task;
            return ValueTask.FromResult(task);
        }

        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryRemove(taskId, out _));

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId)]);

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values]);

        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId ? p : null);

        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            this._profiles[profile.Id] = profile;
            return ValueTask.FromResult(profile);
        }

        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryRemove(profileId, out _));

        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.Values.FirstOrDefault(t => t.WorkspaceId == workspaceId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    private sealed class InMemoryCounterStore : ICounterStore
    {
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Name, CounterScopeMode Scope, string Game), WorkspaceCounterInfo> _counters = new();

        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._counters.TryGetValue((workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant()), out WorkspaceCounterInfo? c) ? c : null);

        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([.. this._counters.Values.Where(c => c.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = (workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant());
            WorkspaceCounterInfo updated = this._counters.AddOrUpdate(
                key,
                _ => new WorkspaceCounterInfo(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, delta, DateTimeOffset.UtcNow),
                (_, existing) => existing with { CurrentValue = existing.CurrentValue + delta, UpdatedAtUtc = DateTimeOffset.UtcNow });
            return ValueTask.FromResult(updated);
        }

        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = (workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant());
            WorkspaceCounterInfo updated = this._counters.AddOrUpdate(
                key,
                _ => new WorkspaceCounterInfo(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, value, DateTimeOffset.UtcNow),
                (_, existing) => existing with { CurrentValue = value, UpdatedAtUtc = DateTimeOffset.UtcNow });
            return ValueTask.FromResult(updated);
        }

        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._counters.TryRemove((workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant()), out _));
    }

    private sealed class InMemoryPermissionStore(Workspace workspace) : IPermissionStore
    {
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Allow);
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(workspaceId == workspace.Id ? workspace : null);
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([]);
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class RecordingOutboundChatDispatcher : IOutboundChatDispatcher
    {
        public List<OutboundChatMessage> Messages { get; } = [];

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    #endregion
}
