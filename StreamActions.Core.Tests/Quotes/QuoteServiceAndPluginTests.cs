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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Localization;
using StreamActions.Core.Platforms;
using StreamActions.Core.Plugins;
using StreamActions.Core.Quotes;
using StreamActions.Core.Tests.Commands;
using Xunit;

namespace StreamActions.Core.Tests.Quotes;

/// <summary>
/// Unit tests for <see cref="QuoteService"/>, <see cref="QuotesPlugin"/>,
/// and the built-in quote command handlers (<c>!quote</c>, <c>!addquote</c>, <c>!editquote</c>, <c>!delquote</c>, <c>!bot quote</c>).
/// </summary>
public sealed class QuoteServiceAndPluginTests
{
    #region AddQuoteAsync

    /// <summary>
    /// Verifies that <see cref="QuoteService.AddQuoteAsync"/> auto-captures the active game category from
    /// <see cref="IStreamStatusProvider"/> and UTC timestamp from <see cref="TimeProvider"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AddQuoteAsync")]
    public async Task AddQuoteAsyncWhenStreamHasActiveCategoryCapturesGameCategoryAndUtcTimestamp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        DefaultStreamStatusProvider statusProvider = new();
        statusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true, gameCategory: "Balatro");
        InMemoryQuoteStore store = new();
        QuoteService service = new(store, statusProvider, fakeTime);

        WorkspaceQuote quote = await service.AddQuoteAsync(workspaceId, "Never lucky!", "Streamer", "twitch", cancellationToken: ct);

        _ = quote.QuoteNumber.Should().Be(1);
        _ = quote.Text.Should().Be("Never lucky!");
        _ = quote.AuthorDisplayName.Should().Be("Streamer");
        _ = quote.GameCategory.Should().Be("Balatro");
        _ = quote.CreatedAtUtc.Should().Be(t0);
    }

    #endregion

    #region DeleteQuoteAsync

    /// <summary>
    /// Verifies that deleting quotes never renumbers subsequent quotes, never reuses deleted IDs,
    /// and preserves integer ordering across <see cref="QuoteService.ListAsync"/> and <see cref="QuoteService.SearchAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DeleteQuoteAsync")]
    public async Task DeleteQuoteAsyncWhenDeletingEarlierQuoteNeverRenumbersOrReusesDeletedIds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 3, 19, 0, 0, TimeSpan.Zero));
        InMemoryQuoteStore store = new();
        QuoteService service = new(store, timeProvider: fakeTime);

        for (int i = 1; i <= 11; i++)
        {
            fakeTime.Advance(TimeSpan.FromMinutes(1));
            _ = await service.AddQuoteAsync(workspaceId, $"Win streak #{i}", "Host", cancellationToken: ct);
        }

        _ = (await service.DeleteQuoteAsync(workspaceId, 2, ct)).Should().BeTrue();
        _ = (await service.DeleteQuoteAsync(workspaceId, 10, ct)).Should().BeTrue();

        WorkspaceQuote twelfth = await service.AddQuoteAsync(workspaceId, "Win streak #12", "Host", cancellationToken: ct);
        _ = twelfth.QuoteNumber.Should().Be(12);

        IReadOnlyList<WorkspaceQuote> all = await service.ListAsync(workspaceId, ct);
        _ = all.Select(static q => q.QuoteNumber).Should().Equal(1, 3, 4, 5, 6, 7, 8, 9, 11, 12);

        IReadOnlyList<WorkspaceQuote> search = await service.SearchAsync(workspaceId, "win streak", ct);
        _ = search.Select(static q => q.QuoteNumber).Should().Equal(1, 3, 4, 5, 6, 7, 8, 9, 11, 12);
    }

    #endregion

    #region GetRandomAsync

    /// <summary>
    /// Verifies that <see cref="QuoteService.GetRandomAsync"/> returns <see langword="null"/> when empty
    /// and selects valid persisted quotes using <see cref="System.Security.Cryptography.RandomNumberGenerator"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "GetRandomAsync")]
    public async Task GetRandomAsyncWhenQuotesExistReturnsPersistedQuoteAndNullWhenEmpty()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryQuoteStore store = new();
        QuoteService service = new(store);

        _ = (await service.GetRandomAsync(workspaceId, ct)).Should().BeNull();

        WorkspaceQuote first = await service.AddQuoteAsync(workspaceId, "Quote One", "Alice", cancellationToken: ct);
        _ = (await service.GetRandomAsync(workspaceId, ct)).Should().BeEquivalentTo(first);

        WorkspaceQuote second = await service.AddQuoteAsync(workspaceId, "Quote Two", "Bob", cancellationToken: ct);
        WorkspaceQuote? pick = await service.GetRandomAsync(workspaceId, ct);
        _ = pick.Should().NotBeNull();
        _ = new[] { first.QuoteNumber, second.QuoteNumber }.Should().Contain(pick.QuoteNumber);
    }

    #endregion

    #region QuotesPluginAndCommands

    /// <summary>
    /// Verifies <see cref="QuotesPlugin"/> initialization, <c>!addquote</c>, <c>!quote</c> (random, by ID, search),
    /// <c>!editquote</c>, <c>!delquote</c>, <c>!bot quote</c>, and gating via <see cref="BuiltInPermissionKeys.FeatureQuotes"/>
    /// and <see cref="BuiltInPermissionKeys.UiQuotesManage"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task QuotesPluginCommandsAndPermissionsEnforcesFeatureQuotesAndUiQuotesManage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
        InMemoryQuoteStore quoteStore = new();
        DefaultStreamStatusProvider statusProvider = new();
        statusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true, gameCategory: "Celeste");
        QuoteService quoteService = new(quoteStore, statusProvider, fakeTime);

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        rig.PermissionStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.GlobalGroupId,
            PermissionKey = BuiltInPermissionKeys.FeatureQuotes,
            State = PermissionState.Allow,
        });
        rig.PermissionStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.ModeratorGroupId,
            PermissionKey = BuiltInPermissionKeys.UiQuotesManage,
            State = PermissionState.Allow,
        });

        ServiceCollection pluginServices = new();
        _ = pluginServices.AddSingleton<IBuiltInCommandRegistry>(rig.BuiltInRegistry);
        _ = pluginServices.AddSingleton<IPermissionRegistry>(rig.PermissionRegistry);
        _ = pluginServices.AddSingleton<IQuoteService>(quoteService);
        _ = pluginServices.AddSingleton(new QuoteCommandHandler(quoteService, scopeFactory: null, rig.PermissionService, rig.Localizer));
        _ = pluginServices.AddSingleton(new AddQuoteCommandHandler(quoteService, scopeFactory: null, rig.PermissionService, rig.Localizer));
        _ = pluginServices.AddSingleton(new EditQuoteCommandHandler(quoteService, scopeFactory: null, rig.PermissionService, rig.Localizer));
        _ = pluginServices.AddSingleton(new DelQuoteCommandHandler(quoteService, scopeFactory: null, rig.PermissionService, rig.Localizer));
        using ServiceProvider pluginProvider = pluginServices.BuildServiceProvider();

        QuotesPlugin plugin = new();
        await plugin.InitializeAsync(new TestPluginContext(pluginProvider), ct);
        await plugin.InitializeAsync(new TestPluginContext(pluginProvider), ct);

        _ = rig.BuiltInRegistry.ResolveByCommandId("bot.quote").Should().NotBeNull();
        _ = rig.BuiltInRegistry.ResolveByCommandId("bot.addquote").Should().NotBeNull();
        _ = rig.BuiltInRegistry.ResolveByCommandId("bot.editquote").Should().NotBeNull();
        _ = rig.BuiltInRegistry.ResolveByCommandId("bot.delquote").Should().NotBeNull();

        // Viewer cannot run !addquote without UiQuotesManage.
        CommandDispatchResult viewerAddDenied = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("addquote", ["Viewer cannot add"], userId: "viewer1", username: "viewer1", displayName: "Viewer1"),
            ct);
        _ = viewerAddDenied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Moderator adds quote #1 via !addquote.
        CommandDispatchResult modAdd = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand(
                "addquote",
                ["Climb", "that", "mountain"],
                rawArguments: "Climb that mountain",
                userId: "mod1",
                username: "mod1",
                displayName: "ModOne",
                designations: PlatformUserDesignations.Moderator),
            ct);
        _ = modAdd.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("#1").And.Contain("Climb that mountain");

        // Moderator adds quote #2 via !bot quote add.
        CommandDispatchResult botAdd = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand(
                "bot",
                ["quote", "add", "Strawberry", "get!"],
                rawArguments: "quote add Strawberry get!",
                userId: "mod1",
                username: "mod1",
                displayName: "ModOne",
                designations: PlatformUserDesignations.Moderator),
            ct);
        _ = botAdd.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("#2").And.Contain("Strawberry get!");

        // Viewer looks up !quote 1, !quote strawberry, and bare !quote.
        CommandDispatchResult byId = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("quote", ["1"], userId: "viewer1", username: "viewer1", displayName: "Viewer1"),
            ct);
        _ = byId.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("Quote #1").And.Contain("Climb that mountain").And.Contain("Celeste");

        CommandDispatchResult bySearch = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("quote", ["strawberry"], rawArguments: "strawberry", userId: "viewer1", username: "viewer1", displayName: "Viewer1"),
            ct);
        _ = bySearch.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("Quote #2").And.Contain("Strawberry get!");

        CommandDispatchResult random = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("quote", userId: "viewer1", username: "viewer1", displayName: "Viewer1"),
            ct);
        _ = random.Executed.Should().BeTrue();

        // Moderator edits quote #1 and deletes quote #1, then adds #3 -> ID is 3 (never reused 1 or renumbered 2).
        CommandDispatchResult editResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand(
                "editquote",
                ["1", "Golden", "berry!"],
                rawArguments: "1 Golden berry!",
                userId: "mod1",
                username: "mod1",
                displayName: "ModOne",
                designations: PlatformUserDesignations.Moderator),
            ct);
        _ = editResult.Executed.Should().BeTrue();
        _ = (await quoteService.GetByNumberAsync(CommandTestHarness.DefaultWorkspaceId, 1, ct))!.Text.Should().Be("Golden berry!");

        CommandDispatchResult delResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand(
                "delquote",
                ["1"],
                rawArguments: "1",
                userId: "mod1",
                username: "mod1",
                displayName: "ModOne",
                designations: PlatformUserDesignations.Moderator),
            ct);
        _ = delResult.Executed.Should().BeTrue();
        _ = (await quoteService.GetByNumberAsync(CommandTestHarness.DefaultWorkspaceId, 1, ct)).Should().BeNull();
        _ = (await quoteService.GetByNumberAsync(CommandTestHarness.DefaultWorkspaceId, 2, ct)).Should().NotBeNull();

        // When FeatureQuotes is denied globally, !quote is rejected.
        _ = rig.PermissionStore.Grants.RemoveAll(static g => g.PermissionKey == BuiltInPermissionKeys.FeatureQuotes);
        rig.PermissionStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.GlobalGroupId,
            PermissionKey = BuiltInPermissionKeys.FeatureQuotes,
            State = PermissionState.Deny,
        });
        await rig.PermissionService.InvalidateWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, ct);

        CommandDispatchResult disabledResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("quote", ["2"], userId: "viewer1", username: "viewer1", displayName: "Viewer1"),
            ct);
        _ = disabledResult.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        await plugin.ShutdownAsync(ct);
    }

    /// <summary>
    /// Verifies that <see cref="StreamActionsLocalizer"/> loads <c>locales/en-US/quotes.json</c>
    /// responses and command triggers.
    /// </summary>
    [Fact]
    [Trait("Member", "GetResponseTemplateAsync")]
    public async Task StreamActionsLocalizerLoadsEnUsQuotesCatalog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        using ServiceProvider cacheProvider = services.BuildServiceProvider();
        HybridCache cache = cacheProvider.GetRequiredService<HybridCache>();

        string localesDir = Path.Combine(AppContext.BaseDirectory, "locales");
        StreamActionsLocalizer localizer = new(
            cache,
            Options.Create(new LocalizationOptions { LocalesDirectory = localesDir }),
            NullLogger<StreamActionsLocalizer>.Instance);

        Guid workspaceId = Guid.CreateVersion7();
        _ = (await localizer.GetResponseTemplateAsync(workspaceId, "quotes", "quoteAdded", cancellationToken: ct)).Should().NotBeNullOrWhiteSpace();
        _ = (await localizer.ResolveCommandIdAsync(workspaceId, "quote", cancellationToken: ct)).Should().Be("bot.quote");
        _ = (await localizer.ResolveCommandIdAsync(workspaceId, "addquote", cancellationToken: ct)).Should().Be("bot.addquote");
        _ = (await localizer.ResolveCommandIdAsync(workspaceId, "editquote", cancellationToken: ct)).Should().Be("bot.editquote");
        _ = (await localizer.ResolveCommandIdAsync(workspaceId, "delquote", cancellationToken: ct)).Should().Be("bot.delquote");
    }

    #endregion

    #region AddStreamActionsCore

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> and <see cref="CorePluginStartup"/>
    /// register quote services, command handlers, and <see cref="QuotesPlugin"/> without captive dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public void AddStreamActionsCoreRegistersQuoteServicesAndPlugin()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);
        new CorePluginStartup().ConfigureServices(services, new PluginHostEnvironment("StreamActions.Core", new DefaultNodeTopology(new NodeBootstrapOptions())));

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        _ = provider.GetRequiredService<IQuoteService>().Should().BeOfType<QuoteService>();
        _ = provider.GetServices<IPlugin>().OfType<QuotesPlugin>().Should().ContainSingle();
    }

    #endregion

    /// <summary>
    /// In-memory <see cref="IQuoteStore"/> test double maintaining monotonic per-workspace quote numbers.
    /// </summary>
    private sealed class InMemoryQuoteStore : IQuoteStore
    {
        /// <summary>
        /// Stored quotes keyed by workspace identifier.
        /// </summary>
        private readonly Dictionary<Guid, List<WorkspaceQuote>> _quotesByWorkspace = [];

        /// <summary>
        /// Monotonic next quote number per workspace.
        /// </summary>
        private readonly Dictionary<Guid, int> _nextNumbers = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote> AddQuoteAsync(
            Guid workspaceId,
            string text,
            string authorDisplayName,
            string? gameCategory,
            DateTimeOffset createdAtUtc,
            CancellationToken cancellationToken = default)
        {
            int next = this._nextNumbers.TryGetValue(workspaceId, out int current) ? current : 1;
            this._nextNumbers[workspaceId] = next + 1;

            WorkspaceQuote quote = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                QuoteNumber = next,
                Text = text,
                AuthorDisplayName = authorDisplayName,
                GameCategory = gameCategory,
                CreatedAtUtc = createdAtUtc,
            };

            if (!this._quotesByWorkspace.TryGetValue(workspaceId, out List<WorkspaceQuote>? list))
            {
                list = [];
                this._quotesByWorkspace[workspaceId] = list;
            }

            list.Add(quote);
            return ValueTask.FromResult(Clone(quote));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetByNumberAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote? found = this._quotesByWorkspace.GetValueOrDefault(workspaceId)?
                .FirstOrDefault(q => q.QuoteNumber == quoteNumber);
            return ValueTask.FromResult(found is null ? null : Clone(found));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(Guid workspaceId, string query, CancellationToken cancellationToken = default)
        {
            List<WorkspaceQuote> list = this._quotesByWorkspace.GetValueOrDefault(workspaceId) ?? [];
            IReadOnlyList<WorkspaceQuote> matches = [.. list
                .Where(q => q.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || q.AuthorDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(q.GameCategory) && q.GameCategory.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(static q => q.QuoteNumber)
                .Select(Clone)];
            return ValueTask.FromResult(matches);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            List<WorkspaceQuote> list = this._quotesByWorkspace.GetValueOrDefault(workspaceId) ?? [];
            IReadOnlyList<WorkspaceQuote> ordered = [.. list.OrderBy(static q => q.QuoteNumber).Select(Clone)];
            return ValueTask.FromResult(ordered);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> EditQuoteAsync(Guid workspaceId, int quoteNumber, string newText, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote? found = this._quotesByWorkspace.GetValueOrDefault(workspaceId)?
                .FirstOrDefault(q => q.QuoteNumber == quoteNumber);
            if (found is null)
            {
                return ValueTask.FromResult<WorkspaceQuote?>(null);
            }

            found.Text = newText;
            return ValueTask.FromResult<WorkspaceQuote?>(Clone(found));
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteQuoteAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default)
        {
            if (!this._quotesByWorkspace.TryGetValue(workspaceId, out List<WorkspaceQuote>? list))
            {
                return ValueTask.FromResult(false);
            }

            int removed = list.RemoveAll(q => q.QuoteNumber == quoteNumber);
            return ValueTask.FromResult(removed > 0);
        }

        /// <summary>
        /// Clones a <see cref="WorkspaceQuote"/> instance.
        /// </summary>
        private static WorkspaceQuote Clone(WorkspaceQuote q) => new()
        {
            Id = q.Id,
            WorkspaceId = q.WorkspaceId,
            QuoteNumber = q.QuoteNumber,
            Text = q.Text,
            AuthorDisplayName = q.AuthorDisplayName,
            GameCategory = q.GameCategory,
            CreatedAtUtc = q.CreatedAtUtc,
        };
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> exposing a service provider for unit testing.
    /// </summary>
    /// <param name="services">The backing service provider.</param>
    private sealed class TestPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }
}
