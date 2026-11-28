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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Twitch.UI.Services;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Plugins;

public sealed class TwitchPluginStartupTests
{
    #region ConfigureServices

    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task ConfigureServicesRegistersAllTwitchPluginUiModuleOAuthSessionHistoryTagsAndActions()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddScoped<IPlatformSessionCredentialProvider>(static _ => new StubPlatformSessionCredentialProvider());
        _ = services.AddStreamActionsCore(configuration);

        PluginHostEnvironment environment = new(
            "StreamActions.Twitch.UI",
            new DefaultNodeTopology(new NodeBootstrapOptions()));

        new TwitchPluginStartup().ConfigureServices(services, environment);

        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
            TwitchPlatformPlugin twitchPlugin = plugins.OfType<TwitchPlatformPlugin>().Should().ContainSingle().Subject;
            _ = twitchPlugin.Id.Should().Be("platform.twitch");
            _ = twitchPlugin.Name.Should().Be("Twitch");
            _ = twitchPlugin.RequiredPlatformId.Should().Be("twitch");

            IReadOnlyList<IPlatformUiModule> uiModules = [.. provider.GetServices<IPlatformUiModule>()];
            TwitchPlatformUiModule twitchUi = uiModules.OfType<TwitchPlatformUiModule>().Should().ContainSingle().Subject;
            _ = twitchUi.PlatformId.Should().Be("twitch");
            _ = twitchUi.DisplayName.Should().Be("Twitch");
            _ = twitchUi.NavCategories.Should().NotBeEmpty();
            _ = twitchUi.NavCategories.SelectMany(static c => c.Items).Should().Contain(static item =>
                !string.IsNullOrWhiteSpace(item.RequiredPermission) && item.SortOrder > 0);

            IReadOnlyList<IPlatformOAuthProvider> oauthProviders = [.. provider.GetServices<IPlatformOAuthProvider>()];
            TwitchPlatformOAuthProvider twitchOAuth = oauthProviders.OfType<TwitchPlatformOAuthProvider>().Should().ContainSingle().Subject;
            _ = twitchPlugin.RequiredPlatformScopes["twitch"].Should().BeEquivalentTo(twitchOAuth.DefaultBroadcasterScopes);
            _ = provider.GetRequiredService<IOptions<TwitchOAuthEndpointOptions>>().Value.Should().NotBeNull();

            using IServiceScope scope = provider.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<ITwitchWorkspaceSessionProvider>().Should().BeOfType<TwitchWorkspaceSessionProvider>();
            _ = provider.GetRequiredService<ITwitchStreamHistoryProvider>().Should().BeOfType<KeyValueTwitchStreamHistoryProvider>();

            IReadOnlyList<ICommandTagHandler> twitchTags =
            [
                .. provider.GetServices<ICommandTagHandler>()
                    .Where(static h => string.Equals(h.PlatformId, "twitch", StringComparison.OrdinalIgnoreCase)),
            ];
            _ = twitchTags.Should().HaveCount(32);

            IReadOnlyList<IPlatformActionHandler> twitchActions =
            [
                .. provider.GetServices<IPlatformActionHandler>()
                    .Where(static a => string.Equals(a.PlatformId, "twitch", StringComparison.OrdinalIgnoreCase)),
            ];
            _ = twitchActions.Should().HaveCount(4);
        }
    }

    #endregion

    #region InitializeAsyncAndShutdownAsync

    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task TwitchPlatformPluginInitializeAndShutdownSucceed()
    {
        ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        await using (services.ConfigureAwait(false))
        {
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            TwitchPlatformPlugin plugin = new(new TwitchPlatformOAuthProvider());
            PluginManager manager = new([plugin], services, eventBus, NullLoggerFactory.Instance);

            await manager.InitializeAllAsync(TestContext.Current.CancellationToken);
            _ = manager.InitializedPluginIds.Should().Contain("platform.twitch");

            await manager.ShutdownAllAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task TwitchPlatformPluginWhenContextIsNullThrowsArgumentNullException()
    {
        TwitchPlatformPlugin plugin = new();

        Func<Task> action = async () => await plugin.InitializeAsync(null!, TestContext.Current.CancellationToken).ConfigureAwait(false);

        _ = await action.Should().ThrowAsync<ArgumentNullException>();
    }

    #endregion

    private sealed class StubPlatformSessionCredentialProvider : IPlatformSessionCredentialProvider
    {
        public ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
            Guid workspaceId,
            string platformId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformWorkspaceSessionCredentials?>(null);

        public ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
            Guid? scopeWorkspaceId,
            string platformId,
            TokenRole role,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformTokenPayload?>(null);
    }
}

