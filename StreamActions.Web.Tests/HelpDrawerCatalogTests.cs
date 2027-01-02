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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Services;
using System.Globalization;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit and bUnit tests covering <see cref="OfflineDocsCatalogProvider"/> and the upgraded
/// searchable catalog experience in <see cref="HelpDrawer"/>.
/// </summary>
public sealed class HelpDrawerCatalogTests
{
    #region OfflineDocsCatalogProvider

    /// <summary>
    /// Verifies that <see cref="OfflineDocsCatalogProvider.Shared"/> loads non-empty embedded
    /// tags, Action Blocks, and permissions catalogs from <c>StreamActions.Web</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "OfflineDocsCatalogProvider")]
    public void Shared_LoadsEmbeddedTagsActionBlocksAndPermissionsCatalogs()
    {
        OfflineDocsCatalogProvider provider = OfflineDocsCatalogProvider.Shared;

        IReadOnlyList<DocsTagEntry> tags = provider.GetTags();
        DocsActionBlocksCatalog actionBlocks = provider.GetActionBlocks();
        IReadOnlyList<DocsPermissionEntry> permissions = provider.GetPermissions();

        _ = tags.Should().NotBeEmpty();
        _ = tags.Should().Contain(static t => string.Equals(t.TagName, "sender", StringComparison.OrdinalIgnoreCase));
        _ = tags.Should().OnlyContain(static t => t.Examples != null && t.Examples.Count > 0 && t.Examples.All(static ex => !string.IsNullOrWhiteSpace(ex)));
        _ = tags.Should().Contain(static t => string.Equals(t.TagName, ">=", StringComparison.Ordinal) && t.Examples != null && t.Examples.Any(static ex => ex.Contains("{>=", StringComparison.Ordinal)));
        _ = tags.Should().Contain(static t => string.Equals(t.TagName, "<=", StringComparison.Ordinal) && t.Examples != null && t.Examples.Any(static ex => ex.Contains("{<=", StringComparison.Ordinal)));
        _ = actionBlocks.Actions.Should().NotBeNullOrEmpty();
        _ = actionBlocks.Triggers.Should().NotBeNullOrEmpty();
        _ = permissions.Should().NotBeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="OfflineDocsCatalogProvider"/> returns empty collections safely
    /// when inspecting an assembly without embedded documentation resources.
    /// </summary>
    [Fact]
    [Trait("Member", "OfflineDocsCatalogProvider")]
    public void Constructor_WhenAssemblyHasNoEmbeddedDocs_ReturnsEmptyCollectionsSafely()
    {
        OfflineDocsCatalogProvider provider = new(typeof(HelpDrawerCatalogTests).Assembly);

        _ = provider.GetTags().Should().BeEmpty();
        _ = provider.GetActionBlocks().Actions.Should().BeEmpty();
        _ = provider.GetActionBlocks().Triggers.Should().BeEmpty();
        _ = provider.GetActionBlocks().Predicates.Should().BeEmpty();
        _ = provider.GetPermissions().Should().BeEmpty();
    }

    #endregion OfflineDocsCatalogProvider

    #region HelpDrawer

    /// <summary>
    /// Verifies that <see cref="HelpDrawer"/> defaults to the route-appropriate catalog tab across
    /// commands, Action Blocks, permissions, global permissions, and fallback routes with zero inline styles.
    /// </summary>
    /// <param name="route">Active panel route.</param>
    /// <param name="expectedTab">Expected selected catalog tab identifier.</param>
    [Theory]
    [Trait("Member", "HelpDrawer")]
    [InlineData("/commands", "tags")]
    [InlineData("/action-blocks", "action-blocks")]
    [InlineData("/permissions", "permissions")]
    [InlineData("/admin/global-permissions", "permissions")]
    [InlineData("/unknown-page", "tags")]
    public void HelpDrawer_SelectsDefaultCatalogTabForRoute(string route, string expectedTab)
    {
        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(route);

        IRenderedComponent<HelpDrawer> drawer = context.Render<HelpDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        IElement activeTab = drawer.Find($"[data-help-catalog-tab='{expectedTab}']");
        _ = activeTab.GetAttribute("aria-selected").Should().Be("true");
        _ = drawer.Find($"[data-help-catalog-list='{expectedTab}']").Should().NotBeNull();
        _ = drawer.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that the live search box filters embedded catalog entries across matching queries
    /// and displays an empty-match notice when no entry matches.
    /// </summary>
    [Fact]
    [Trait("Member", "HelpDrawer")]
    public async Task HelpDrawer_LiveSearch_FiltersTagsAndShowsNoMatchesState()
    {
        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/commands");

        IRenderedComponent<HelpDrawer> drawer = context.Render<HelpDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        IElement search = drawer.Find("[data-help-search='true']");
        await drawer.InvokeAsync(() => search.Input("url_encode"));

        drawer.WaitForAssertion(() =>
        {
            IReadOnlyList<IElement> items = drawer.FindAll("[data-help-catalog-item='tag']");
            _ = items.Should().NotBeEmpty();
            _ = items.Should().Contain(static el => el.TextContent.Contains("{url_encode}", StringComparison.OrdinalIgnoreCase));
        });

        await drawer.InvokeAsync(() => drawer.Find("[data-help-search='true']").Input("zzz_definitely_missing_tag_xyz"));

        drawer.WaitForAssertion(() =>
        {
            _ = drawer.FindAll("[data-help-catalog-item='tag']").Should().BeEmpty();
            _ = drawer.Find("[data-help-no-matches='true']").Should().NotBeNull();
        });
    }

    /// <summary>
    /// Verifies that clicking a copy snippet button invokes <c>streamActionsShell.copyText</c>
    /// with the snippet text and renders localized <c>Copied</c> feedback.
    /// </summary>
    [Fact]
    [Trait("Member", "HelpDrawer")]
    public async Task HelpDrawer_CopySnippetButton_InvokesClipboardHelperAndShowsCopiedFeedback()
    {
        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = context.JSInterop.Setup<bool>("streamActionsShell.copyText", _ => true).SetResult(true);

        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/commands");

        IRenderedComponent<HelpDrawer> drawer = context.Render<HelpDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        await drawer.InvokeAsync(() => drawer.Find("[data-help-search='true']").Input("sender"));
        IElement copyButton = drawer.Find("[data-help-copy-snippet='true']");
        string expectedSnippet = copyButton.GetAttribute("data-help-snippet-value") ?? string.Empty;
        _ = expectedSnippet.Should().NotBeNullOrWhiteSpace();

        await drawer.InvokeAsync(() => copyButton.Click());

        drawer.WaitForAssertion(() => _ = drawer.Find("[data-help-copy-snippet='true']").TextContent.Trim().Should().Be("Copied"));

        _ = context.JSInterop.Invocations
            .Should().Contain(invocation =>
                string.Equals(invocation.Identifier, "streamActionsShell.copyText", StringComparison.Ordinal)
                && invocation.Arguments.Count == 1
                && string.Equals(Convert.ToString(invocation.Arguments[0], CultureInfo.InvariantCulture), expectedSnippet, StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that <see cref="HelpDrawer"/> renders tag usage examples, matches search queries
    /// against example text, and copies an example snippet via <c>streamActionsShell.copyText</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "HelpDrawer")]
    public async Task HelpDrawer_TagExamples_RenderFilterAndCopyViaClipboardHelper()
    {
        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = context.JSInterop.Setup<bool>("streamActionsShell.copyText", _ => true).SetResult(true);

        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/commands");

        IRenderedComponent<HelpDrawer> drawer = context.Render<HelpDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        await drawer.InvokeAsync(() => drawer.Find("[data-help-search='true']").Input("\"rock\" \"paper\""));

        drawer.WaitForAssertion(() =>
        {
            _ = drawer.FindAll("[data-help-examples='true']").Should().NotBeEmpty();
            _ = drawer.FindAll("[data-help-catalog-item='tag']")
                .Should().Contain(static el => el.TextContent.Contains("{random_choice}", StringComparison.OrdinalIgnoreCase));
        });

        IElement exampleCopyButton = drawer.Find("[data-help-copy-example='true']");
        string expectedExample = exampleCopyButton.GetAttribute("data-help-snippet-value") ?? string.Empty;
        _ = expectedExample.Should().NotBeNullOrWhiteSpace();

        await drawer.InvokeAsync(() => exampleCopyButton.Click());

        drawer.WaitForAssertion(() => _ = drawer.Find("[data-help-copy-example='true']").TextContent.Trim().Should().Be("Copied"));

        _ = context.JSInterop.Invocations
            .Should().Contain(invocation =>
                string.Equals(invocation.Identifier, "streamActionsShell.copyText", StringComparison.Ordinal)
                && invocation.Arguments.Count == 1
                && string.Equals(Convert.ToString(invocation.Arguments[0], CultureInfo.InvariantCulture), expectedExample, StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that <see cref="HelpDrawer"/> applies optional <c>docs</c> localization overrides
    /// while falling back to the embedded English catalog description when unoverridden.
    /// </summary>
    [Fact]
    [Trait("Member", "HelpDrawer")]
    public async Task HelpDrawer_AppliesDocsLocaleOverrideAndFallsBackToEmbeddedDescription()
    {
        const string overrideDescription = "Localized override for sender template tag.";
        Dictionary<string, string> strings = new(StringComparer.Ordinal)
        {
            ["docs:tags.core.sender.description"] = overrideDescription,
        };

        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = context.Services.AddSingleton<IStreamActionsLocalizer>(new StubLocalizer(strings));
        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/commands");

        IRenderedComponent<HelpDrawer> drawer = context.Render<HelpDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        await drawer.InvokeAsync(() => drawer.Find("[data-help-search='true']").Input("sender"));

        drawer.WaitForAssertion(() =>
        {
            IReadOnlyList<IElement> descs = drawer.FindAll("[data-help-catalog-desc='true']");
            _ = descs.Should().Contain(static el => el.TextContent.Contains(overrideDescription, StringComparison.Ordinal));
            _ = descs.Should().Contain(static el => !el.TextContent.Contains(overrideDescription, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(el.TextContent));
        });
    }

    #endregion HelpDrawer

    /// <summary>
    /// Minimal <see cref="IStreamActionsLocalizer"/> double returning configured module-prefixed UI strings.
    /// </summary>
    /// <param name="strings">Configured strings keyed by <c>{module}:{key}</c>.</param>
    private sealed class StubLocalizer(IReadOnlyDictionary<string, string> strings) : IStreamActionsLocalizer
    {
        /// <inheritdoc/>
        public LocalizedString this[string name] => strings.TryGetValue(name, out string? value) ? new(name, value, false) : new(name, name, true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => this[name];

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(strings.GetValueOrDefault($"{module}:{key}"));

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(strings.TryGetValue($"{module}:{key}", out string? value) ? value : key);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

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
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc/>
        public void ReloadCatalogs()
        {
        }
    }
}
