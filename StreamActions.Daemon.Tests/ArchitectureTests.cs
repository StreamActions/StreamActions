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
using Microsoft.EntityFrameworkCore;
using NetArchTest.Rules;
using StreamActions.Common;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Plugins;
using StreamActions.Scripting.Runtime;
using StreamActions.Twitch.Api;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.YouTube.Api;
using StreamActions.YouTube.UI.Plugins;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace StreamActions.Daemon.Tests;

/// <summary>
/// Architecture boundary and layer-isolation tests enforced via <c>NetArchTest.Rules</c>.
/// </summary>
public sealed class ArchitectureTests
{
    #region Private Constants

    /// <summary>
    /// The twelve required functional-area subnamespaces exposed by <c>StreamActions.Abstractions</c>.
    /// </summary>
    private static readonly string[] _expectedAbstractionNamespaces =
    [
        "StreamActions.Abstractions.Plugins",
        "StreamActions.Abstractions.Events",
        "StreamActions.Abstractions.Platforms",
        "StreamActions.Abstractions.Messaging",
        "StreamActions.Abstractions.Commands",
        "StreamActions.Abstractions.Templates",
        "StreamActions.Abstractions.Actions",
        "StreamActions.Abstractions.Permissions",
        "StreamActions.Abstractions.Storage",
        "StreamActions.Abstractions.Localization",
        "StreamActions.Abstractions.Security",
        "StreamActions.Abstractions.Overlays",
    ];

    /// <summary>
    /// The six required functional-area namespaces for persisted entities in <c>StreamActions.Core</c>.
    /// </summary>
    private static readonly string[] _expectedCoreEntityNamespaces =
    [
        "StreamActions.Core.Entities.Auth",
        "StreamActions.Core.Entities.Workspaces",
        "StreamActions.Core.Entities.Permissions",
        "StreamActions.Core.Entities.Platforms",
        "StreamActions.Core.Entities.Features",
        "StreamActions.Core.Entities.Configuration",
    ];

    /// <summary>
    /// The six required functional-area namespaces for EF Core entity configurations in <c>StreamActions.Database</c>.
    /// </summary>
    private static readonly string[] _expectedDatabaseConfigurationNamespaces =
    [
        "StreamActions.Database.Configurations.Auth",
        "StreamActions.Database.Configurations.Workspaces",
        "StreamActions.Database.Configurations.Permissions",
        "StreamActions.Database.Configurations.Platforms",
        "StreamActions.Database.Configurations.Features",
        "StreamActions.Database.Configurations.Configuration",
    ];

    /// <summary>
    /// The seventeen production assembly names across the solution checked for zero P/Invoke declarations.
    /// </summary>
    private static readonly string[] _expectedProductionAssemblyNames =
    [
        "StreamActions.Common",
        "StreamActions.Abstractions",
        "StreamActions.Web.Abstractions",
        "StreamActions.Twitch",
        "StreamActions.YouTube",
        "StreamActions.Discord",
        "StreamActions.Integrations",
        "StreamActions.Core",
        "StreamActions.Database",
        "StreamActions.Scripting",
        "StreamActions.Web",
        "StreamActions.Twitch.UI",
        "StreamActions.YouTube.UI",
        "StreamActions.Discord.UI",
        "StreamActions.Integrations.UI",
        "StreamActions.PluginCli",
        "StreamActions.Daemon",
    ];

    #endregion Private Constants

    #region Common Layer Boundaries

    /// <summary>
    /// Verifies that <c>StreamActions.Common</c> has zero dependencies on any other <c>StreamActions.*</c> assembly or namespace, EF Core, ASP.NET Core, or ClearScript.
    /// </summary>
    [Fact]
    [Trait("Member", "CommonDependencies")]
    public void StreamActionsCommon_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(Util).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Abstractions",
            "StreamActions.Web.Abstractions",
            "StreamActions.Core",
            "StreamActions.Database",
            "StreamActions.Scripting",
            "StreamActions.Web",
            "StreamActions.Daemon",
            "StreamActions.PluginCli",
            "StreamActions.Twitch",
            "StreamActions.Twitch.UI",
            "StreamActions.YouTube",
            "StreamActions.YouTube.UI",
            "StreamActions.Discord",
            "StreamActions.Discord.UI",
            "StreamActions.Integrations",
            "StreamActions.Integrations.UI",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];
        string[] forbiddenReferencePrefixes =
        [
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];

        AssertNoForbiddenDependencies(assembly, forbiddenTargets, forbiddenReferencePrefixes);

        string[] solutionReferences =
        [
            .. assembly.GetReferencedAssemblies()
                .Select(static a => a.Name ?? string.Empty)
                .Where(static n => n.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase)),
        ];
        _ = solutionReferences.Should().BeEmpty();
    }

    #endregion Common Layer Boundaries

    #region Abstractions Layer Boundaries

    /// <summary>
    /// Verifies that <c>StreamActions.Abstractions</c> has zero dependencies on host/persistence/web layers or frameworks.
    /// </summary>
    [Fact]
    [Trait("Member", "AbstractionsDependencies")]
    public void StreamActionsAbstractions_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(IPlugin).Assembly;

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "StreamActions.Core",
                "StreamActions.Database",
                "StreamActions.Web",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore")
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Abstractions</c> exposes public types across all twelve functional-area subnamespaces.
    /// </summary>
    [Fact]
    [Trait("Member", "AbstractionsNamespaces")]
    public void StreamActionsAbstractions_ExposesAllTwelveFunctionalAreaSubnamespaces()
    {
        Assembly assembly = typeof(IPlugin).Assembly;
        Type[] exportedTypes = assembly.GetExportedTypes();

        HashSet<string> actualNamespaces = exportedTypes
            .Select(static t => t.Namespace ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        _ = actualNamespaces.Should().BeEquivalentTo(_expectedAbstractionNamespaces);
    }

    #endregion Abstractions Layer Boundaries

    #region Web Abstractions Layer Boundaries

    /// <summary>
    /// Verifies that <c>StreamActions.Web.Abstractions</c> has zero forbidden dependencies and keeps all public types in the flat <c>StreamActions.Web.Abstractions</c> namespace.
    /// </summary>
    [Fact]
    [Trait("Member", "WebAbstractionsDependenciesAndNamespace")]
    public void StreamActionsWebAbstractions_HasZeroForbiddenDependenciesAndFlatNamespace()
    {
        Assembly assembly = typeof(IPlatformUiModule).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));

        Type[] exportedTypes = assembly.GetExportedTypes();
        _ = exportedTypes.Should().NotBeEmpty();
        _ = exportedTypes.Select(static t => t.Namespace).Should().AllBe("StreamActions.Web.Abstractions");
    }

    #endregion Web Abstractions Layer Boundaries

    #region Plugin Isolation

    /// <summary>
    /// Verifies that <c>StreamActions.Twitch</c> references only <c>StreamActions.Common</c> within the solution and has zero forbidden layer or framework dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchLibraryIsolation")]
    public void StreamActionsTwitch_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(TwitchApi).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Abstractions",
            "StreamActions.Web.Abstractions",
            "StreamActions.Core",
            "StreamActions.Database",
            "StreamActions.Scripting",
            "StreamActions.Web",
            "StreamActions.Daemon",
            "StreamActions.PluginCli",
            "StreamActions.Twitch.UI",
            "StreamActions.YouTube",
            "StreamActions.YouTube.UI",
            "StreamActions.Discord",
            "StreamActions.Discord.UI",
            "StreamActions.Integrations",
            "StreamActions.Integrations.UI",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];
        string[] forbiddenReferencePrefixes =
        [
            "StreamActions.Abstractions",
            "StreamActions.Core",
            "StreamActions.Database",
            "StreamActions.Scripting",
            "StreamActions.Web",
            "StreamActions.Daemon",
            "StreamActions.PluginCli",
            "StreamActions.Twitch.UI",
            "StreamActions.YouTube",
            "StreamActions.Discord",
            "StreamActions.Integrations",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];

        AssertNoForbiddenDependencies(assembly, forbiddenTargets, forbiddenReferencePrefixes);

        string[] solutionReferences =
        [
            .. assembly.GetReferencedAssemblies()
                .Select(static a => a.Name ?? string.Empty)
                .Where(static n => n.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase)),
        ];
        _ = solutionReferences.Should().BeEquivalentTo(["StreamActions.Common"]);
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Twitch.UI</c> does not reference <c>StreamActions.Core</c>, <c>StreamActions.Database</c>, or <c>StreamActions.Web</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "TwitchUiPluginIsolation")]
    public void StreamActionsTwitchUi_DoesNotReferenceHostOrDatabaseLayers()
    {
        Assembly assembly = typeof(TwitchPluginStartup).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            string.Equals(name, "StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Web", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.YouTube</c> references only <c>StreamActions.Common</c> within the solution and has zero host, persistence, or web dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "YouTubeLibraryIsolation")]
    public void StreamActionsYouTube_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(YouTubeApi).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));

        string[] solutionReferences = [.. referencedAssemblies.Where(static n => n.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase))];
        _ = solutionReferences.Should().BeEquivalentTo(["StreamActions.Common"]);
    }

    /// <summary>
    /// Verifies that <c>StreamActions.YouTube.UI</c> does not reference <c>StreamActions.Core</c>, <c>StreamActions.Database</c>, <c>StreamActions.Web</c>, or Entity Framework Core.
    /// </summary>
    [Fact]
    [Trait("Member", "YouTubeUiPluginIsolation")]
    public void StreamActionsYouTubeUi_DoesNotReferenceHostOrDatabaseLayers()
    {
        Assembly assembly = typeof(YouTubePluginStartup).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            string.Equals(name, "StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.PluginCli</c> has zero dependency on <c>StreamActions.YouTube</c> or <c>StreamActions.YouTube.UI</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "PluginCliIsolation")]
    public void StreamActionsPluginCli_DoesNotReferenceYouTube()
    {
        Assembly assembly = Assembly.Load("StreamActions.PluginCli");

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny("StreamActions.YouTube", "StreamActions.YouTube.UI")
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.YouTube", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Discord</c> references only <c>StreamActions.Common</c> within the solution and has zero host, persistence, or web dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "DiscordLibraryIsolation")]
    public void StreamActionsDiscord_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(DiscordRestClient).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));

        string[] solutionReferences = [.. referencedAssemblies.Where(static n => n.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase))];
        _ = solutionReferences.Should().BeEquivalentTo(["StreamActions.Common"]);
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Discord.UI</c> does not reference <c>StreamActions.Core</c>, <c>StreamActions.Database</c>, <c>StreamActions.Web</c>, or Entity Framework Core.
    /// </summary>
    [Fact]
    [Trait("Member", "DiscordUiPluginIsolation")]
    public void StreamActionsDiscordUi_DoesNotReferenceHostOrDatabaseLayers()
    {
        Assembly assembly = typeof(DiscordPluginStartup).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            string.Equals(name, "StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.PluginCli</c> has zero dependency on <c>StreamActions.Discord</c> or <c>StreamActions.Discord.UI</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "PluginCliIsolation")]
    public void StreamActionsPluginCli_DoesNotReferenceDiscord()
    {
        Assembly assembly = Assembly.Load("StreamActions.PluginCli");

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny("StreamActions.Discord", "StreamActions.Discord.UI")
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Discord", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Integrations</c> references only <c>StreamActions.Common</c> within the solution and has zero host, persistence, or web dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "IntegrationsLibraryIsolation")]
    public void StreamActionsIntegrations_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(IntegrationProviderIds).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));

        string[] solutionReferences = [.. referencedAssemblies.Where(static n => n.StartsWith("StreamActions.", StringComparison.OrdinalIgnoreCase))];
        _ = solutionReferences.Should().BeEquivalentTo(["StreamActions.Common"]);
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Integrations.UI</c> does not reference <c>StreamActions.Core</c>, <c>StreamActions.Database</c>, <c>StreamActions.Web</c>, or Entity Framework Core.
    /// </summary>
    [Fact]
    [Trait("Member", "IntegrationsUiPluginIsolation")]
    public void StreamActionsIntegrationsUi_DoesNotReferenceHostOrDatabaseLayers()
    {
        Assembly assembly = typeof(IntegrationsPluginStartup).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Core",
            "StreamActions.Database",
            "Microsoft.EntityFrameworkCore",
            .. GetStreamActionsWebTargets(),
        ];

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            string.Equals(name, "StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.PluginCli</c> has zero dependency on <c>StreamActions.Integrations</c> or <c>StreamActions.Integrations.UI</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "PluginCliIsolation")]
    public void StreamActionsPluginCli_DoesNotReferenceIntegrations()
    {
        Assembly assembly = Assembly.Load("StreamActions.PluginCli");

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny("StreamActions.Integrations", "StreamActions.Integrations.UI")
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(static name =>
            name.StartsWith("StreamActions.Integrations", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that <c>StreamActions.PluginCli</c> has zero dependencies on host, persistence, web, scripting, platform SDK, UI RCL, EF Core, ASP.NET Core, or ClearScript layers.
    /// </summary>
    [Fact]
    [Trait("Member", "PluginCliIsolation")]
    public void StreamActionsPluginCli_HasZeroForbiddenDependencies()
    {
        Assembly assembly = Assembly.Load("StreamActions.PluginCli");
        string[] forbiddenTargets =
        [
            "StreamActions.Database",
            "StreamActions.Web",
            "StreamActions.Web.Abstractions",
            "StreamActions.Daemon",
            "StreamActions.Scripting",
            "StreamActions.Twitch",
            "StreamActions.Twitch.UI",
            "StreamActions.YouTube",
            "StreamActions.YouTube.UI",
            "StreamActions.Discord",
            "StreamActions.Discord.UI",
            "StreamActions.Integrations",
            "StreamActions.Integrations.UI",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];
        string[] forbiddenReferencePrefixes =
        [
            "StreamActions.Database",
            "StreamActions.Web",
            "StreamActions.Daemon",
            "StreamActions.Scripting",
            "StreamActions.Twitch",
            "StreamActions.YouTube",
            "StreamActions.Discord",
            "StreamActions.Integrations",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];

        AssertNoForbiddenDependencies(assembly, forbiddenTargets, forbiddenReferencePrefixes);
    }

    #endregion Plugin Isolation

    #region Core and Database Functional Organization

    /// <summary>
    /// Verifies that <c>StreamActions.Core</c> contains zero types in the legacy <c>Abstractions</c>, <c>Models</c>, or <c>Services</c> namespaces.
    /// </summary>
    [Fact]
    [Trait("Member", "CoreNamespaceOrganization")]
    public void StreamActionsCore_ContainsZeroLegacyCatchAllNamespaceTypes()
    {
        Assembly coreAssembly = typeof(Core.ServiceCollectionExtensions).Assembly;

        NetArchTest.Rules.TestResult result = Types.InAssembly(coreAssembly)
            .ShouldNot()
            .ResideInNamespaceMatching(@"^StreamActions\.Core\.(Abstractions|Models|Services)(\.|$)")
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] legacyTypes =
        [
            .. coreAssembly.GetTypes()
                .Where(static t => t.Namespace is not null
                    && (string.Equals(t.Namespace, "StreamActions.Core.Abstractions", StringComparison.Ordinal)
                        || t.Namespace.StartsWith("StreamActions.Core.Abstractions.", StringComparison.Ordinal)
                        || string.Equals(t.Namespace, "StreamActions.Core.Models", StringComparison.Ordinal)
                        || t.Namespace.StartsWith("StreamActions.Core.Models.", StringComparison.Ordinal)
                        || string.Equals(t.Namespace, "StreamActions.Core.Services", StringComparison.Ordinal)
                        || t.Namespace.StartsWith("StreamActions.Core.Services.", StringComparison.Ordinal)))
                .Select(static t => t.FullName ?? t.Name),
        ];

        _ = legacyTypes.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that all entity types under <c>StreamActions.Core.Entities.*</c> reside exclusively in the six functional-area namespaces.
    /// </summary>
    [Fact]
    [Trait("Member", "CoreEntityNamespaces")]
    public void StreamActionsCore_EntitiesResideInSixFunctionalAreaNamespaces()
    {
        Assembly coreAssembly = typeof(Core.ServiceCollectionExtensions).Assembly;

        Type[] entityTypes =
        [
            .. coreAssembly.GetTypes()
                .Where(static t => t.Namespace is not null
                    && !t.IsNested
                    && (string.Equals(t.Namespace, "StreamActions.Core.Entities", StringComparison.Ordinal)
                        || t.Namespace.StartsWith("StreamActions.Core.Entities.", StringComparison.Ordinal))),
        ];

        _ = entityTypes.Should().NotBeEmpty();

        HashSet<string> actualNamespaces = entityTypes
            .Select(static t => t.Namespace ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        _ = actualNamespaces.Should().BeEquivalentTo(_expectedCoreEntityNamespaces);
    }

    /// <summary>
    /// Verifies that all <see cref="IEntityTypeConfiguration{TEntity}"/> implementations in <c>StreamActions.Database</c> reside in the six functional-area configuration namespaces.
    /// </summary>
    [Fact]
    [Trait("Member", "DatabaseConfigurationNamespaces")]
    public void StreamActionsDatabase_EntityConfigurationsResideInSixFunctionalAreaNamespaces()
    {
        Assembly databaseAssembly = typeof(Database.StreamActionsDbContext).Assembly;

        Type[] configurationTypes =
        [
            .. databaseAssembly.GetTypes()
                .Where(static t => t is { IsClass: true, IsAbstract: false }
                    && t.GetInterfaces().Any(static i =>
                        i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>))),
        ];

        _ = configurationTypes.Should().NotBeEmpty();

        HashSet<string> actualNamespaces = configurationTypes
            .Select(static t => t.Namespace ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        _ = actualNamespaces.Should().BeEquivalentTo(_expectedDatabaseConfigurationNamespaces);
    }

    #endregion Core and Database Functional Organization

    #region Core and Scripting Layer Boundaries

    /// <summary>
    /// Verifies that <c>StreamActions.Core</c> has zero dependencies on persistence, web, daemon, scripting, CLI, platform SDK/UI, EF Core, ASP.NET Core, or ClearScript layers.
    /// </summary>
    [Fact]
    [Trait("Member", "CoreDependencies")]
    public void StreamActionsCore_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(Core.ServiceCollectionExtensions).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Database",
            "StreamActions.Web",
            "StreamActions.Web.Abstractions",
            "StreamActions.Daemon",
            "StreamActions.Scripting",
            "StreamActions.PluginCli",
            "StreamActions.Twitch",
            "StreamActions.Twitch.UI",
            "StreamActions.YouTube",
            "StreamActions.YouTube.UI",
            "StreamActions.Discord",
            "StreamActions.Discord.UI",
            "StreamActions.Integrations",
            "StreamActions.Integrations.UI",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];
        string[] forbiddenReferencePrefixes =
        [
            "StreamActions.Database",
            "StreamActions.Web",
            "StreamActions.Daemon",
            "StreamActions.Scripting",
            "StreamActions.PluginCli",
            "StreamActions.Twitch",
            "StreamActions.YouTube",
            "StreamActions.Discord",
            "StreamActions.Integrations",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.ClearScript",
        ];

        AssertNoForbiddenDependencies(assembly, forbiddenTargets, forbiddenReferencePrefixes);
    }

    /// <summary>
    /// Verifies that <c>StreamActions.Scripting</c> has zero dependencies on persistence, web, daemon, EF Core, or ASP.NET Core layers.
    /// </summary>
    [Fact]
    [Trait("Member", "ScriptingDependencies")]
    public void StreamActionsScripting_HasZeroForbiddenDependencies()
    {
        Assembly assembly = typeof(ClearScriptRuntimeService).Assembly;
        string[] forbiddenTargets =
        [
            "StreamActions.Database",
            "StreamActions.Web",
            "StreamActions.Web.Abstractions",
            "StreamActions.Daemon",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
        ];
        string[] forbiddenReferencePrefixes =
        [
            "StreamActions.Database",
            "StreamActions.Web",
            "StreamActions.Daemon",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
        ];

        AssertNoForbiddenDependencies(assembly, forbiddenTargets, forbiddenReferencePrefixes);
    }

    #endregion Core and Scripting Layer Boundaries

    #region Native Interop Boundaries

    /// <summary>
    /// Verifies that none of the seventeen production assemblies declare any P/Invoke methods via <see cref="DllImportAttribute"/>, <c>LibraryImportAttribute</c>, or <see cref="MethodAttributes.PinvokeImpl"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ZeroPInvoke")]
    public void AllProductionAssemblies_ContainZeroPInvokeDeclarations()
    {
        const BindingFlags DeclaredMethodFlags =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;

        Assembly[] assemblies = GetAllProductionAssemblies();
        string[] assemblyNames = [.. assemblies.Select(static a => a.GetName().Name ?? string.Empty)];
        _ = assemblyNames.Should().BeEquivalentTo(_expectedProductionAssemblyNames);

        List<string> violations = [];

        foreach (Assembly assembly in assemblies)
        {
            string assemblyName = assembly.GetName().Name ?? assembly.FullName ?? string.Empty;

            foreach (Type type in assembly.GetTypes())
            {
                foreach (MethodInfo method in type.GetMethods(DeclaredMethodFlags))
                {
                    bool hasPInvokeImpl = (method.Attributes & MethodAttributes.PinvokeImpl) != 0;
                    bool hasDllImport = method.IsDefined(typeof(DllImportAttribute), inherit: false);
                    bool hasLibraryImport = method.IsDefined(typeof(LibraryImportAttribute), inherit: false);

                    if (hasPInvokeImpl || hasDllImport || hasLibraryImport)
                    {
                        violations.Add($"{assemblyName}: {type.FullName}.{method.Name}");
                    }
                }
            }
        }

        _ = violations.Should().BeEmpty(
            $"Production assemblies must not declare P/Invoke methods, but found: {string.Join(", ", violations)}");
    }

    #endregion Native Interop Boundaries

    #region Private Helpers

    /// <summary>
    /// Asserts that <paramref name="assembly"/> has no type dependencies or referenced assemblies matching the forbidden targets and prefixes.
    /// </summary>
    /// <param name="assembly">The production assembly to inspect.</param>
    /// <param name="forbiddenTargets">Namespace or type prefixes checked via <see cref="NetArchTest.Rules"/>.</param>
    /// <param name="forbiddenReferencePrefixes">Assembly name prefixes disallowed in <see cref="Assembly.GetReferencedAssemblies"/>.</param>
    private static void AssertNoForbiddenDependencies(
        Assembly assembly,
        string[] forbiddenTargets,
        string[] forbiddenReferencePrefixes)
    {
        string assemblyName = assembly.GetName().Name ?? assembly.FullName ?? string.Empty;

        NetArchTest.Rules.TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenTargets)
            .GetResult();

        _ = result.IsSuccessful.Should().BeTrue(
            $"Assembly {assemblyName} has failing types: {string.Join(", ", result.FailingTypeNames ?? [])}");

        string[] referencedAssemblies = [.. assembly.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty)];
        _ = referencedAssemblies.Should().NotContain(name =>
            forbiddenReferencePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Returns all seventeen production assemblies in the solution.
    /// </summary>
    /// <returns>Array containing each production <see cref="Assembly"/>.</returns>
    private static Assembly[] GetAllProductionAssemblies() => [
            typeof(Util).Assembly,
            typeof(IPlugin).Assembly,
            typeof(IPlatformUiModule).Assembly,
            typeof(TwitchApi).Assembly,
            typeof(YouTubeApi).Assembly,
            typeof(DiscordRestClient).Assembly,
            typeof(IntegrationProviderIds).Assembly,
            typeof(Core.ServiceCollectionExtensions).Assembly,
            typeof(Database.StreamActionsDbContext).Assembly,
            typeof(ClearScriptRuntimeService).Assembly,
            typeof(Web.WebAssemblyRegistry).Assembly,
            typeof(TwitchPluginStartup).Assembly,
            typeof(YouTubePluginStartup).Assembly,
            typeof(DiscordPluginStartup).Assembly,
            typeof(IntegrationsPluginStartup).Assembly,
            Assembly.Load("StreamActions.PluginCli"),
            Assembly.Load("StreamActions.Daemon"),
        ];

    /// <summary>
    /// Collects all <c>StreamActions.Web</c> subnamespaces and root-namespace type full names without matching <c>StreamActions.Web.Abstractions</c>.
    /// </summary>
    /// <returns>Distinct dependency target strings for <see cref="NetArchTest.Rules"/>.</returns>
    private static string[] GetStreamActionsWebTargets()
    {
        Assembly webAssembly = typeof(Web.WebAssemblyRegistry).Assembly;
        HashSet<string> targets = new(StringComparer.Ordinal);

        foreach (Type type in webAssembly.GetTypes())
        {
            if (string.IsNullOrEmpty(type.Namespace))
            {
                continue;
            }

            if (string.Equals(type.Namespace, "StreamActions.Web", StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(type.FullName))
                {
                    _ = targets.Add(type.FullName);
                }

                continue;
            }

            if (type.Namespace.StartsWith("StreamActions.Web.", StringComparison.Ordinal)
                && !type.Namespace.StartsWith("StreamActions.Web.Abstractions", StringComparison.Ordinal))
            {
                _ = targets.Add(type.Namespace);
            }
        }

        return [.. targets];
    }

    #endregion Private Helpers
}
