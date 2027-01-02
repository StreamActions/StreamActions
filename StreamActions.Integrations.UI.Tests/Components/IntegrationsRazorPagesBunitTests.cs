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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Localization;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Charity.DonorDrive;
using StreamActions.Integrations.Charity.JustGiving;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Components.Pages;
using StreamActions.Integrations.UI.Components.Widgets;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Social;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using StreamActions.Web.Abstractions;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Components;

/// <summary>
/// bUnit component tests for all Integrations Razor pages, the upgraded dashboard diagnostics widget,
/// and <see cref="IntegrationsManagementService"/> under <c>de-DE</c> culture.
/// </summary>
public sealed class IntegrationsRazorPagesBunitTests
{
    #region Helper Types

    /// <summary>
    /// Configurable stub <see cref="IPanelWorkspaceContext"/> for Integrations bUnit tests.
    /// </summary>
    private sealed class StubPanelWorkspaceContext : IPanelWorkspaceContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId { get; set; } = Guid.Parse("22222222-2222-2222-2222-222222222222");

        /// <inheritdoc/>
        public string? ActiveWorkspaceName { get; set; } = "Integrations Test Workspace";

        /// <inheritdoc/>
        public string? ActiveWorkspaceSlug { get; set; } = "integrations-test";

        /// <inheritdoc/>
        public string? PrimaryPlatformId { get; set; } = "twitch";

        /// <summary>
        /// Gets the explicitly allowed permission keys.
        /// </summary>
        public HashSet<string> AllowedPermissions { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gets or sets whether unspecified permission keys evaluate to allowed.
        /// </summary>
        public bool DefaultAllow { get; set; } = true;

        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged;

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.AllowedPermissions.Contains(permissionKey) || this.DefaultAllow);

        /// <summary>
        /// Raises <see cref="WorkspaceChanged"/> to verify reactive refreshes.
        /// </summary>
        public void RaiseWorkspaceChanged() => this.WorkspaceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Test <see cref="IStreamActionsLocalizer"/> returning dotted keys so fallback strings and missing-key handling are exercised.
    /// </summary>
    private sealed class TestIntegrationsLocalizer : IStreamActionsLocalizer
    {
        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: false);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] =>
            new(name, string.Format(CultureInfo.InvariantCulture, name, arguments), resourceNotFound: false);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>($"{module}.{key}");

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult($"{module}.{key}");

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>($"{module}.{key}");

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US", "de-DE"]);

        /// <inheritdoc/>
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Simple in-memory <see cref="IPluginStateStore"/> double tracking enabled states per workspace and plugin ID.
    /// </summary>
    private sealed class InMemoryPluginStateStore : IPluginStateStore
    {
        /// <summary>
        /// Stored plugin states keyed by workspace and plugin ID.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PluginId), PluginWorkspaceState> _states = [];

        /// <inheritdoc/>
        public ValueTask<PluginWorkspaceState?> GetStateAsync(Guid workspaceId, string pluginId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._states.TryGetValue((workspaceId, pluginId), out PluginWorkspaceState? state) ? state : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PluginWorkspaceState>> GetStatesForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PluginWorkspaceState>>([.. this._states.Where(p => p.Key.WorkspaceId == workspaceId).Select(static p => p.Value)]);

        /// <inheritdoc/>
        public ValueTask SetEnabledAsync(Guid workspaceId, string pluginId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            this._states[(workspaceId, pluginId)] = new PluginWorkspaceState(workspaceId, pluginId, isEnabled, DateTimeOffset.UtcNow);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsEnabledForWorkspaceAsync(Guid workspaceId, string pluginId, bool defaultEnabled = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._states.TryGetValue((workspaceId, pluginId), out PluginWorkspaceState? state) ? state.IsEnabled : defaultEnabled);
    }

    /// <summary>
    /// Recording <see cref="ISecretRedactor"/> test double verifying secrets are registered for log scrubbing.
    /// </summary>
    private sealed class RecordingSecretRedactor : ISecretRedactor
    {
        /// <summary>
        /// Gets all secret values registered during the test.
        /// </summary>
        public List<string> RegisteredSecrets { get; } = [];

        /// <inheritdoc/>
        public string? Redact(string? input)
        {
            if (input is null)
            {
                return null;
            }

            string result = input;
            foreach (string secret in this.RegisteredSecrets)
            {
                result = result.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
            }

            return result;
        }

        /// <inheritdoc/>
        public void RegisterSecret(string secretValue) => this.RegisteredSecrets.Add(secretValue);
    }

    /// <summary>
    /// Stub <see cref="IIntegrationsManagementService"/> recording actions for focused Razor page bUnit tests.
    /// </summary>
    private sealed class StubIntegrationsManagementService : IIntegrationsManagementService
    {
        /// <summary>
        /// Gets the chronological list of actions invoked by rendered Razor components.
        /// </summary>
        public List<string> Actions { get; } = [];

        /// <summary>
        /// Gets or sets the last synthetic test event request received.
        /// </summary>
        public SyntheticTestEventRequest? LastSyntheticRequest { get; set; }

        /// <summary>
        /// Gets or sets the last charity settings saved.
        /// </summary>
        public CharityProviderSettings? LastSavedCharitySettings { get; set; }

        /// <summary>
        /// Gets or sets the last deduplication config saved.
        /// </summary>
        public AggregatorDeduplicationConfig? LastSavedDedup { get; set; }

        /// <summary>
        /// Gets or sets the last social config saved.
        /// </summary>
        public SocialWorkspaceConfig? LastSavedSocialConfig { get; set; }

        /// <summary>
        /// Gets or sets the returned Tips overview model.
        /// </summary>
        public TipsOverviewModel TipsOverview { get; set; } = CreateDefaultTipsOverview();

        /// <summary>
        /// Gets or sets the returned Charity overview model.
        /// </summary>
        public CharityOverviewModel CharityOverview { get; set; } = CreateDefaultCharityOverview();

        /// <summary>
        /// Gets or sets the returned Social overview model.
        /// </summary>
        public SocialOverviewModel SocialOverview { get; set; } = CreateDefaultSocialOverview();

        /// <summary>
        /// Gets or sets the returned Diagnostics widget snapshot.
        /// </summary>
        public IntegrationsDiagnosticsSnapshot DiagnosticsSnapshot { get; set; } = CreateDefaultDiagnostics();

        /// <inheritdoc/>
        public ValueTask<TipsOverviewModel> GetTipsOverviewAsync(Guid workspaceId, Uri? baseUri = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.TipsOverview);

        /// <inheritdoc/>
        public ValueTask<CharityOverviewModel> GetCharityOverviewAsync(Guid workspaceId, Uri? baseUri = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.CharityOverview);

        /// <inheritdoc/>
        public ValueTask<SocialOverviewModel> GetSocialOverviewAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.SocialOverview);

        /// <inheritdoc/>
        public ValueTask<IntegrationsDiagnosticsSnapshot> GetDiagnosticsSnapshotAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.DiagnosticsSnapshot);

        /// <inheritdoc/>
        public ValueTask SaveProviderEnabledAsync(Guid workspaceId, string providerId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            this.Actions.Add($"Toggle:{providerId}:{isEnabled}");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> SaveProviderSecretAsync(Guid workspaceId, string providerId, string? secretValue, bool clearExisting = false, CancellationToken cancellationToken = default)
        {
            this.Actions.Add(clearExisting ? $"ClearSecret:{providerId}" : $"SaveSecret:{providerId}");
            return ValueTask.FromResult(!string.IsNullOrWhiteSpace(secretValue) || clearExisting);
        }

        /// <inheritdoc/>
        public ValueTask SaveAggregatorDeduplicationAsync(Guid workspaceId, AggregatorDeduplicationConfig config, CancellationToken cancellationToken = default)
        {
            this.LastSavedDedup = config;
            this.Actions.Add("SaveDedup");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<CharityProviderSettings> SaveCharitySettingsAsync(Guid workspaceId, CharityProviderSettings settings, string? donorDriveTenantUrlInput = null, CancellationToken cancellationToken = default)
        {
            this.LastSavedCharitySettings = settings;
            this.Actions.Add($"SaveCharity:{donorDriveTenantUrlInput ?? string.Empty}");
            return ValueTask.FromResult(settings);
        }

        /// <inheritdoc/>
        public ValueTask<SocialWorkspaceConfig> SaveSocialSettingsAsync(Guid workspaceId, SocialWorkspaceConfig config, SocialProviderMetadata metadata, DiscordSocialRoutingConfig discordRouting, CancellationToken cancellationToken = default)
        {
            this.LastSavedSocialConfig = config;
            this.Actions.Add("SaveSocial");
            return ValueTask.FromResult(config);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<SocialAutoPostPreviewItem>> PreviewSocialAutoPostAsync(Guid workspaceId, string? postTemplate, string? title, string? game, TimeSpan? uptime, Uri? streamUrl, CancellationToken cancellationToken = default)
        {
            this.Actions.Add("PreviewSocial");
            string rendered = (postTemplate ?? string.Empty)
                .Replace("{title}", title ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("{game}", game ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("{nl}", "\n", StringComparison.OrdinalIgnoreCase);
            return ValueTask.FromResult<IReadOnlyList<SocialAutoPostPreviewItem>>(
            [
                new("mastodon", "Mastodon", rendered, rendered.Length, rendered.Length, rendered.Length, rendered, rendered.Length, rendered.Length, rendered.Length, false, false, SocialOverflowBehaviors.Truncate),
                new("bluesky", "Bluesky", rendered, rendered.Length, rendered.Length, rendered.Length, rendered, rendered.Length, rendered.Length, rendered.Length, false, false, SocialOverflowBehaviors.Truncate),
                new("threads", "Threads", rendered, rendered.Length, rendered.Length, rendered.Length, rendered, rendered.Length, rendered.Length, rendered.Length, false, false, SocialOverflowBehaviors.Truncate),
            ]);
        }

        /// <inheritdoc/>
        public ValueTask<SyntheticTestEventResult> SendSyntheticTestEventAsync(Guid workspaceId, SyntheticTestEventRequest request, CancellationToken cancellationToken = default)
        {
            this.LastSyntheticRequest = request;
            this.Actions.Add($"Synthetic:{request.EventKind}");
            bool held = request.MessageText?.Contains("blocked", StringComparison.OrdinalIgnoreCase) == true;
            return ValueTask.FromResult(new SyntheticTestEventResult
            {
                Accepted = !held,
                WasHeldForModeration = held,
                WasDropped = false,
                WasBlockedByPermission = false,
                EventKind = request.EventKind,
                ProviderId = "streamlabs",
                Reason = held ? "moderation_hold" : null,
            });
        }

        /// <summary>
        /// Creates a populated default Tips overview fixture.
        /// </summary>
        /// <returns>The fixture model.</returns>
        private static TipsOverviewModel CreateDefaultTipsOverview() => new()
        {
            WorkspaceId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            RequiresHttpsGuidance = true,
            BaseHostDisplay = "http://localhost:5000",
            Deduplication = new AggregatorDeduplicationConfig
            {
                AllowRelayedTwitchEvents = false,
                AllowRelayedYouTubeEvents = false,
            },
            Providers =
            [
                MakeProvider(IntegrationProviderIds.Streamlabs, "Streamlabs", IntegrationArea.Tips, true, true, false, false, "Socket API Token", "Shared EIO=3 (Tips + Charity)"),
                MakeProvider(IntegrationProviderIds.StreamElements, "StreamElements", IntegrationArea.Tips, false, false, false, false, "JWT Token", "Idle"),
                MakeProvider(IntegrationProviderIds.TipeeeStream, "TipeeeStream", IntegrationArea.Tips, false, false, false, false, "API Key", "Idle"),
                MakeProvider(IntegrationProviderIds.KoFi, "Ko-fi", IntegrationArea.Tips, true, true, true, true, "Verification Token"),
                MakeProvider(IntegrationProviderIds.Patreon, "Patreon", IntegrationArea.Tips, false, false, true, false, "Webhook Signing Secret"),
                MakeProvider(IntegrationProviderIds.BuyMeACoffee, "Buy Me a Coffee", IntegrationArea.Tips, false, false, true, true, "Webhook Signing Secret"),
                MakeProvider(IntegrationProviderIds.Fourthwall, "Fourthwall", IntegrationArea.Tips, false, false, true, true, "Dashboard Signing Secret", setupNote: "Copy the signing secret directly from the Fourthwall dashboard."),
                MakeProvider(IntegrationProviderIds.Throne, "Throne", IntegrationArea.Tips, false, false, true, true, "Ed25519 Public Key", setupNote: "Surprise gifts conceal item names and thumbnails."),
            ],
        };

        /// <summary>
        /// Creates a populated default Charity overview fixture.
        /// </summary>
        /// <returns>The fixture model.</returns>
        private static CharityOverviewModel CreateDefaultCharityOverview() => new()
        {
            WorkspaceId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            RequiresHttpsGuidance = true,
            DonorDrivePresets = DonorDriveTenantPresets.All,
            Settings = new CharityProviderSettings
            {
                DonorDrivePresetId = "extra-life",
                DonorDriveTenantBaseUri = DonorDriveTenantPresets.ExtraLife.BaseUri,
                DonorDrivePollIntervalSeconds = 15,
                JustGivingTier = JustGivingApiTiers.Standard,
                StreamlabsCharityTeamSlug = "demo-team",
            },
            Diagnostics = new CharityWorkspaceDiagnostics(
                Guid.Parse("22222222-2222-2222-2222-222222222222"),
                new DonorDriveDiagnostics(true, DonorDriveTenantPresets.ExtraLife.BaseUri, TimeSpan.FromSeconds(15), 12, 7, "\"abc123\"", DateTimeOffset.UtcNow),
                new JustGivingQuotaSnapshot(JustGivingApiTiers.Standard, 25_000, 1_250, 23_750, DateTimeOffset.UtcNow.AddHours(6), TimeSpan.FromHours(6), 1, 10, null, false, null),
                new StreamlabsCharityDiagnostics(true, true, true, false, false, TimeSpan.FromSeconds(30), 3, DateTimeOffset.UtcNow, null)),
            Providers =
            [
                MakeProvider(IntegrationProviderIds.Tiltify, "Tiltify", IntegrationArea.Charity, true, true, true, true, "Webhook Signing Secret"),
                MakeProvider(IntegrationProviderIds.DonorDrive, "DonorDrive", IntegrationArea.Charity, true, true, false, false, string.Empty),
                MakeProvider(IntegrationProviderIds.JustGiving, "JustGiving", IntegrationArea.Charity, true, true, false, false, "Bb-Api-Subscription-Key"),
                MakeProvider(IntegrationProviderIds.StreamlabsCharity, "Streamlabs Charity", IntegrationArea.Charity, true, true, false, false, "Milestone Widget Token", "Shared EIO=3 (Tips + Charity)"),
            ],
        };

        /// <summary>
        /// Creates a populated default Social overview fixture.
        /// </summary>
        /// <returns>The fixture model.</returns>
        private static SocialOverviewModel CreateDefaultSocialOverview() => new()
        {
            WorkspaceId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Config = new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>(StringComparer.OrdinalIgnoreCase)
                {
                    [IntegrationProviderIds.Mastodon] = new()
                    {
                        PlatformId = IntegrationProviderIds.Mastodon,
                        Enabled = true,
                        InstanceUrl = new("https://mastodon.example/"),
                        MaxCharacters = 750,
                    },
                    [IntegrationProviderIds.Bluesky] = new()
                    {
                        PlatformId = IntegrationProviderIds.Bluesky,
                        Enabled = true,
                        LinkedAccountId = "did:plc:creator123",
                    },
                    [IntegrationProviderIds.Threads] = new()
                    {
                        PlatformId = IntegrationProviderIds.Threads,
                        Enabled = true,
                        LinkedAccountId = "threads-999",
                    },
                },
                AutoPost = new SocialAutoPostSettings
                {
                    GoLiveEnabled = true,
                    GoLiveTemplate = "Live now: {title} — {game}{nl}{stream_url}",
                    PeriodicIntervalMinutes = 180,
                },
                RepostRewards = new SocialRepostRewardSettings
                {
                    Enabled = true,
                    PointsAmount = 75,
                    CooldownMinutes = 240,
                },
            }.Normalize(),
            Metadata = new SocialProviderMetadata
            {
                BlueskyAuthMode = "oauth",
                ThreadsIsPrivateProfile = true,
                ThreadsTokenExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(5),
                ThreadsPermissionGrantExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(4),
            },
            ThreadsHealth = new ThreadsTokenHealthUiModel
            {
                IsPrivateProfile = true,
                DaysUntilTokenExpiry = 5,
                NeedsTokenRefresh = true,
                DaysUntilPrivateReauth = 4,
                NeedsManualPrivateProfileReauth = true,
            },
            DiscordRouting = new DiscordSocialRoutingConfig
            {
                Enabled = true,
                MastodonChannelId = "1001",
                BlueskyChannelId = "1002",
                ThreadsChannelId = "1003",
            },
            RegisteredHandles =
            [
                new SocialRegisteredHandle
                {
                    PlatformId = IntegrationProviderIds.Bluesky,
                    ViewerUserId = "u-1",
                    ViewerDisplayName = "Alice",
                    Handle = "alice.bsky.social",
                    AccountId = "did:plc:alice",
                },
                new SocialRegisteredHandle
                {
                    PlatformId = IntegrationProviderIds.Mastodon,
                    ViewerUserId = "u-2",
                    ViewerDisplayName = "Bob",
                    Handle = "@bob@mastodon.example",
                    AccountId = "42",
                },
            ],
            Providers =
            [
                MakeProvider(IntegrationProviderIds.Mastodon, "Mastodon", IntegrationArea.Social, true, true, false, false, "Access Token"),
                MakeProvider(IntegrationProviderIds.Bluesky, "Bluesky", IntegrationArea.Social, true, true, false, false, "OAuth Token"),
                MakeProvider(IntegrationProviderIds.Threads, "Threads", IntegrationArea.Social, true, true, false, false, "Long-Lived Access Token"),
            ],
        };

        /// <summary>
        /// Creates a populated default diagnostics widget fixture.
        /// </summary>
        /// <returns>The fixture snapshot.</returns>
        private static IntegrationsDiagnosticsSnapshot CreateDefaultDiagnostics() => new()
        {
            WorkspaceId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            QueuedWebhooks = 4,
            LastTipSummary = "DonorOne ($12.50)",
            LastCharitySummary = "HelperTwo ($25.00)",
            StreamlabsSocketState = "Shared EIO=3 (Tips + Charity)",
            StreamlabsSocketShared = true,
            StreamElementsSocketState = "Connected",
            TipeeeStreamSocketState = "Idle",
            DonorDrive = new DonorDriveDiagnostics(true, DonorDriveTenantPresets.ExtraLife.BaseUri, TimeSpan.FromSeconds(15), 10, 6, "\"etag1\"", DateTimeOffset.UtcNow),
            StreamlabsCharity = new StreamlabsCharityDiagnostics(true, true, true, true, true, TimeSpan.FromSeconds(30), 2, DateTimeOffset.UtcNow, "404 fallback"),
            JustGiving = new JustGivingQuotaSnapshot(JustGivingApiTiers.Free, 1_000, 250, 750, DateTimeOffset.UtcNow.AddHours(3), TimeSpan.FromHours(3), 0, 10, null, false, null),
            ThreadsHealth = new ThreadsTokenHealthUiModel
            {
                IsPrivateProfile = true,
                DaysUntilTokenExpiry = 12,
                NeedsTokenRefresh = false,
                DaysUntilPrivateReauth = 6,
                NeedsManualPrivateProfileReauth = true,
            },
        };

        /// <summary>
        /// Creates a non-sensitive provider status stub model.
        /// </summary>
        private static IntegrationProviderStatusModel MakeProvider(
            string providerId,
            string displayName,
            IntegrationArea area,
            bool isEnabled,
            bool hasSecret,
            bool supportsWebhook,
            bool isWebhookOnly,
            string secretLabel,
            string? socketState = null,
            string? setupNote = null) => new()
            {
                ProviderId = providerId,
                DisplayName = displayName,
                Area = area,
                IsEnabled = isEnabled,
                IsConfigured = hasSecret,
                HasSecretConfigured = hasSecret,
                MaskedSecretPlaceholder = hasSecret ? IntegrationsManagementKeys.SecretMaskPlaceholder : null,
                SupportsSecret = !string.IsNullOrWhiteSpace(secretLabel),
                SecretLabel = secretLabel,
                SupportsWebhook = supportsWebhook,
                IsWebhookOnly = isWebhookOnly,
                WebhookUrl = supportsWebhook ? $"http://localhost:5000/webhooks/integrations/22222222-2222-2222-2222-222222222222/{providerId}" : null,
                SocketState = socketState,
                SetupNote = setupNote,
            };
    }

    /// <summary>
    /// Pre-wired bUnit harness registering Integrations UI stubs and <c>de-DE</c> localization support.
    /// </summary>
    private sealed class IntegrationsBunitHarness : BunitContext
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="IntegrationsBunitHarness"/> class.
        /// </summary>
        public IntegrationsBunitHarness()
        {
            this.Management = new StubIntegrationsManagementService();
            this.WorkspaceContext = new StubPanelWorkspaceContext();
            this.Localizer = new TestIntegrationsLocalizer();

            _ = this.Services.AddSingleton<IIntegrationsManagementService>(this.Management);
            _ = this.Services.AddSingleton<IPanelWorkspaceContext>(this.WorkspaceContext);
            _ = this.Services.AddSingleton<IStreamActionsLocalizer>(this.Localizer);
        }

        /// <summary>
        /// Gets the stub management service.
        /// </summary>
        public StubIntegrationsManagementService Management { get; }

        /// <summary>
        /// Gets the stub workspace context.
        /// </summary>
        public StubPanelWorkspaceContext WorkspaceContext { get; }

        /// <summary>
        /// Gets the test localizer.
        /// </summary>
        public TestIntegrationsLocalizer Localizer { get; }
    }

    #endregion Helper Types

    #region Helper Methods

    private static CultureInfo SwitchUiCulture(string cultureName)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        return previous;
    }

    #endregion Helper Methods

    #region IntegrationsDiagnosticsWidget

    [Fact]
    [Trait("Member", nameof(IntegrationsDiagnosticsWidget))]
    public void IntegrationsDiagnosticsWidget_WhenRenderedUnderDeDeCulture_ShowsLiveMetricsSvgGaugeAndZeroInlineStyles()
    {
        CultureInfo previous = SwitchUiCulture("de-DE");
        try
        {
            using IntegrationsBunitHarness harness = new();
            IRenderedComponent<IntegrationsDiagnosticsWidget> widget = harness.Render<IntegrationsDiagnosticsWidget>();

            _ = widget.Find("[data-integrations-diagnostics-widget]").Should().NotBeNull();
            _ = widget.Find("[data-integrations-queued-webhooks='4']").Should().NotBeNull();
            _ = widget.Find("[data-integrations-widget-shared-socket]").TextContent.Should().Contain("Shared EIO=3");
            _ = widget.Find("[data-integrations-widget-charity]").TextContent.Should().Contain("Socket-only fallback");
            _ = widget.Find("[data-integrations-widget-charity]").TextContent.Should().Contain("6");
            _ = widget.Find("[data-integrations-widget-justgiving] svg[role='progressbar']").Should().NotBeNull();
            _ = widget.Find("[data-integrations-widget-threads-private]").TextContent.Should().Contain("90d private re-auth");
            _ = widget.FindAll("[style]").Should().BeEmpty();

            harness.WorkspaceContext.RaiseWorkspaceChanged();
            _ = widget.Find("[data-integrations-diagnostics-widget]").Should().NotBeNull();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    #endregion IntegrationsDiagnosticsWidget

    #region IntegrationsTips

    [Fact]
    [Trait("Member", nameof(IntegrationsTips))]
    public void IntegrationsTips_WhenRenderedAcrossAuthStates_EnforcesGatesSavesSettingsAndSimulatesTestEvents()
    {
        CultureInfo previous = SwitchUiCulture("de-DE");
        try
        {
            using IntegrationsBunitHarness noWsHarness = new();
            noWsHarness.WorkspaceContext.ActiveWorkspaceId = null;
            IRenderedComponent<IntegrationsTips> noWs = noWsHarness.Render<IntegrationsTips>();
            _ = noWs.Find("[data-integrations-tips-no-workspace]").Should().NotBeNull();
            _ = noWs.FindAll("[style]").Should().BeEmpty();

            using IntegrationsBunitHarness deniedHarness = new();
            deniedHarness.WorkspaceContext.DefaultAllow = false;
            IRenderedComponent<IntegrationsTips> denied = deniedHarness.Render<IntegrationsTips>();
            _ = denied.Find("[data-integrations-tips-unauthorized]").Should().NotBeNull();
            _ = denied.FindAll("[style]").Should().BeEmpty();

            using IntegrationsBunitHarness harness = new();
            IRenderedComponent<IntegrationsTips> page = harness.Render<IntegrationsTips>();
            _ = page.Find("[data-integrations-tips-page]").Should().NotBeNull();
            _ = page.Find("[data-integrations-https-guidance]").Should().NotBeNull();
            _ = page.Find("[data-provider-card='fourthwall']").TextContent.Should().Contain("Fourthwall dashboard");
            _ = page.Find("[data-provider-card='throne']").TextContent.Should().Contain("Surprise gifts");
            _ = page.FindAll("[data-provider-card]").Should().HaveCount(8);
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-dedup-twitch]").Change(true);
            page.Find("[data-save-dedup]").Click();
            _ = harness.Management.LastSavedDedup?.AllowRelayedTwitchEvents.Should().BeTrue();

            page.Find("[data-sim-message]").Change("blocked message");
            page.Find("[data-send-synthetic-event]").Click();
            _ = harness.Management.Actions.Should().Contain("Synthetic:tip");
            _ = page.Find("[data-sim-result]").TextContent.Should().Contain("Held for Moderation: Yes");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    #endregion IntegrationsTips

    #region IntegrationsCharity

    [Fact]
    [Trait("Member", nameof(IntegrationsCharity))]
    public void IntegrationsCharity_WhenRenderedUnderDeDeCulture_ShowsSvgQuotaGaugeSharedSocketAndSaves()
    {
        CultureInfo previous = SwitchUiCulture("de-DE");
        try
        {
            using IntegrationsBunitHarness harness = new();
            IRenderedComponent<IntegrationsCharity> page = harness.Render<IntegrationsCharity>();

            _ = page.Find("[data-integrations-charity-page]").Should().NotBeNull();
            _ = page.Find("[data-donordrive-304-hits='7']").Should().NotBeNull();
            _ = page.Find("[data-justgiving-quota-gauge] svg[role='progressbar']").Should().NotBeNull();
            _ = page.Find("[data-justgiving-reset-countdown]").TextContent.Should().Contain("00:00 UTC");
            _ = page.Find("[data-streamlabs-charity-socket-badge]").TextContent.Should().Contain("Shared EIO=3");
            _ = page.Find("[data-provider-card='streamlabs_charity']").TextContent.Should().Contain("optional");
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-save-charity]").Click();
            _ = harness.Management.Actions.Should().Contain(a => a.StartsWith("SaveCharity:", StringComparison.Ordinal));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    #endregion IntegrationsCharity

    #region IntegrationsSocial

    [Fact]
    [Trait("Member", nameof(IntegrationsSocial))]
    public void IntegrationsSocial_WhenRendered_ShowsCountersPreviewThreadsNoticesHandleSearchAndZeroInlineStyles()
    {
        CultureInfo previous = SwitchUiCulture("de-DE");
        try
        {
            using IntegrationsBunitHarness harness = new();
            IRenderedComponent<IntegrationsSocial> page = harness.Render<IntegrationsSocial>();

            _ = page.Find("[data-integrations-social-page]").Should().NotBeNull();
            _ = page.Find("[data-mastodon-max-chars='750']").Should().NotBeNull();
            _ = page.Find("[data-threads-token-countdown]").TextContent.Should().Contain("5d remaining");
            _ = page.Find("[data-threads-private-reauth]").TextContent.Should().Contain("90-day private-profile manual re-auth");
            _ = page.Find("[data-threads-repost-unsupported]").TextContent.Should().Contain("unsupported");
            _ = page.Find("[data-social-live-counters]").TextContent.Should().Contain("300 graphemes / 3000 bytes");
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-social-preview-btn]").Click();
            _ = page.FindAll("[data-preview-platform]").Should().HaveCount(3);
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-repost-handle-search]").Input("alice");
            _ = page.FindAll("[data-handle-row]").Should().ContainSingle()
                .Which.GetAttribute("data-handle-row").Should().Be("alice.bsky.social");

            page.Find("[data-save-social]").Click();
            _ = harness.Management.Actions.Should().Contain("SaveSocial");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Verifies that the scrollable viewer handle registry table wrapper is keyboard-focusable with a region role and accessible label.
    /// </summary>
    [Fact]
    [Trait("Member", nameof(IntegrationsSocial))]
    public void IntegrationsSocial_WhenRendered_MakesHandleTableRegionKeyboardFocusable()
    {
        using IntegrationsBunitHarness harness = new();
        IRenderedComponent<IntegrationsSocial> page = harness.Render<IntegrationsSocial>();

        IElement tableWrap = page.Find(".sa-integrations-table-wrap");
        using AssertionScope scope = new();
        _ = tableWrap.GetAttribute("tabindex").Should().Be("0");
        _ = tableWrap.GetAttribute("role").Should().Be("region");
        _ = tableWrap.GetAttribute("aria-label").Should().NotBeNullOrWhiteSpace();
    }

    #endregion IntegrationsSocial

    #region IntegrationsManagementService

    [Fact]
    [Trait("Member", nameof(IntegrationsManagementService))]
    public async Task IntegrationsManagementService_ProtectsSecretsPreservesDiscordKeysAndDispatchesSyntheticEvents()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        InMemoryPluginStateStore pluginStates = new();
        RecordingSecretRedactor redactor = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        IDataProtectionProvider dataProtection = new EphemeralDataProtectionProvider();

        await kv.SetAsync(
            workspaceId,
            IntegrationsManagementKeys.DiscordSettingsTableName,
            IntegrationsManagementKeys.DiscordContentFeedSectionName,
            IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
            JsonSerializer.Serialize(new
            {
                enabled = false,
                twitchClipsChannelId = "999",
                youTubeVideosChannelId = "888",
                maxItemsPerPoll = 10,
                platformChannelIds = new Dictionary<string, string> { ["twitch"] = "777" },
            }),
            ct);

        ServiceCollection services = [];
        _ = services.AddSingleton<IWorkspaceKeyValueStore>(kv);
        _ = services.AddSingleton<IPluginStateStore>(pluginStates);
        _ = services.AddSingleton<ISecretRedactor>(redactor);
        _ = services.AddSingleton<IDataProtectionProvider>(dataProtection);
        _ = services.AddSingleton<IPlatformEventCoordinator>(coordinator);
        await using ServiceProvider provider = services.BuildServiceProvider();

        IntegrationsManagementService sut = new(kv, provider, timeProvider);

        _ = await sut.SaveProviderSecretAsync(workspaceId, IntegrationProviderIds.KoFi, "super-secret-kofi-token", cancellationToken: ct);
        await sut.SaveProviderEnabledAsync(workspaceId, IntegrationProviderIds.KoFi, true, ct);

        string? stored = await kv.GetStringAsync(
            workspaceId,
            IntegrationsManagementKeys.SecretsTableName,
            IntegrationProviderIds.KoFi,
            "verification_token",
            defaultValue: null,
            ct);
        _ = stored.Should().StartWith(IntegrationsManagementKeys.ProtectedSecretPrefix);
        _ = stored.Should().NotContain("super-secret-kofi-token");
        _ = redactor.RegisteredSecrets.Should().Contain("super-secret-kofi-token");

        TipsOverviewModel tips = await sut.GetTipsOverviewAsync(workspaceId, new("http://127.0.0.1:5000/"), ct);
        _ = tips.RequiresHttpsGuidance.Should().BeTrue();
        IntegrationProviderStatusModel kofi = tips.Providers!.Should().ContainSingle(p => p.ProviderId == IntegrationProviderIds.KoFi).Subject;
        _ = kofi.HasSecretConfigured.Should().BeTrue();
        _ = kofi.MaskedSecretPlaceholder.Should().Be(IntegrationsManagementKeys.SecretMaskPlaceholder);
        _ = kofi.IsEnabled.Should().BeTrue();
        _ = kofi.WebhookUrl.Should().Be($"http://127.0.0.1:5000/webhooks/integrations/{workspaceId:D}/kofi");

        _ = await sut.SaveSocialSettingsAsync(
            workspaceId,
            SocialWorkspaceConfig.CreateDefault(),
            new SocialProviderMetadata { BlueskyAuthMode = "app_password" },
            new DiscordSocialRoutingConfig
            {
                Enabled = true,
                BlueskyChannelId = "555",
                BlueskyPostsChannelId = "556",
            },
            ct);

        string? mergedJson = await kv.GetStringAsync(
            workspaceId,
            IntegrationsManagementKeys.DiscordSettingsTableName,
            IntegrationsManagementKeys.DiscordContentFeedSectionName,
            IntegrationsManagementKeys.DiscordContentFeedConfigVariable,
            defaultValue: null,
            ct);
        JsonObject? merged = JsonNode.Parse(mergedJson!) as JsonObject;
        _ = merged!["twitchClipsChannelId"]!.GetValue<string>().Should().Be("999");
        _ = merged["youTubeVideosChannelId"]!.GetValue<string>().Should().Be("888");
        _ = merged["maxItemsPerPoll"]!.GetValue<int>().Should().Be(10);
        _ = merged["platformChannelIds"]!["twitch"]!.GetValue<string>().Should().Be("777");
        _ = merged["platformChannelIds"]!["bluesky"]!.GetValue<string>().Should().Be("555");
        _ = merged["platformActivityChannelIds"]!["bluesky"]!["posts"]!.GetValue<string>().Should().Be("556");

        SyntheticTestEventResult sim = await sut.SendSyntheticTestEventAsync(
            workspaceId,
            new SyntheticTestEventRequest
            {
                EventKind = "wishlist",
                ActorName = "GiftSender",
                ItemName = "Secret Keyboard",
                IsSurpriseGift = true,
                MessageText = "Enjoy!",
            },
            ct);
        _ = sim.Accepted.Should().BeTrue();
        NormalizedPlatformEvent dispatched = coordinator.Events.Should().ContainSingle().Subject;
        _ = dispatched.Metadata!["isTest"].Should().Be("true");
        _ = dispatched.Metadata[IntegrationMetadataKeys.ItemName].Should().Be(WorkspaceIntegrationLedgerService.SurpriseGiftMask);

        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new("https://stream.example.com/")).Should().BeFalse();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new("http://stream.example.com/")).Should().BeTrue();
        _ = IntegrationsUiHelpers.IsLocalOrLanHost(new("https://192.168.1.50:5001/")).Should().BeTrue();
    }

    /// <summary>
    /// Verifies that <see cref="IntegrationsManagementService"/> prefers <see cref="PlatformShardingSettings.PublicWebhookBaseUrl"/>
    /// when configured and falls back to the panel base URI or a relative webhook route otherwise.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "BuildWebhookUrl")]
    public async Task BuildWebhookUrl_WhenPublicWebhookBaseUrlConfigured_UsesConfiguredBaseUrlAndWebhookRoute()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        ServiceCollection services = [];
        await using ServiceProvider provider = services.BuildServiceProvider();

        StubPlatformShardingSettingsProvider configuredProvider = new("https://hooks.example.com/edge/");
        IntegrationsManagementService configuredSut = new(kv, provider, shardingSettingsProvider: configuredProvider);

        TipsOverviewModel configuredTips = await configuredSut.GetTipsOverviewAsync(workspaceId, new("http://127.0.0.1:5000/"), ct);
        CharityOverviewModel configuredCharity = await configuredSut.GetCharityOverviewAsync(workspaceId, new("http://127.0.0.1:5000/"), ct);

        IntegrationProviderStatusModel kofi = configuredTips.Providers.Should().ContainSingle(p => p.ProviderId == IntegrationProviderIds.KoFi).Subject;
        IntegrationProviderStatusModel tiltify = configuredCharity.Providers.Should().ContainSingle(p => p.ProviderId == IntegrationProviderIds.Tiltify).Subject;
        _ = kofi.WebhookUrl.Should().Be($"https://hooks.example.com/edge/webhooks/integrations/{workspaceId:D}/kofi");
        _ = tiltify.WebhookUrl.Should().Be($"https://hooks.example.com/edge/webhooks/integrations/{workspaceId:D}/tiltify");

        StubPlatformShardingSettingsProvider emptyProvider = new("   ");
        IntegrationsManagementService emptySut = new(kv, provider, shardingSettingsProvider: emptyProvider);
        TipsOverviewModel relativeTips = await emptySut.GetTipsOverviewAsync(workspaceId, baseUri: null, ct);
        IntegrationProviderStatusModel relativeKofi = relativeTips.Providers.Should().ContainSingle(p => p.ProviderId == IntegrationProviderIds.KoFi).Subject;
        _ = relativeKofi.WebhookUrl.Should().Be($"/webhooks/integrations/{workspaceId:D}/kofi");
    }

    /// <summary>
    /// Stub <see cref="IPlatformShardingSettingsProvider"/> returning a fixed <see cref="PlatformShardingSettings.PublicWebhookBaseUrl"/> value.
    /// </summary>
    /// <param name="publicWebhookBaseUrl">The configured public webhook base URL to return.</param>
    private sealed class StubPlatformShardingSettingsProvider(string? publicWebhookBaseUrl) : IPlatformShardingSettingsProvider
    {
        /// <inheritdoc/>
        public event EventHandler? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<PlatformShardingSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PlatformShardingSettings(publicWebhookBaseUrl, 50, "auto"));
    }

    #endregion IntegrationsManagementService
}
