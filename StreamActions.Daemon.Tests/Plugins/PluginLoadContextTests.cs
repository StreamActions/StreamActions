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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Configuration;
using StreamActions.Daemon.Plugins;
using StreamActions.Daemon.Services;
using System.Reflection;
using System.Runtime.Loader;
using Xunit;

namespace StreamActions.Daemon.Tests.Plugins;

public sealed class PluginLoadContextTests
{
    #region Load
    [Fact]
    [Trait("Member", "Load")]
    public void Load_PreservesHostContractTypeIdentityAndIsolatesPrivateDependencies()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginOneDir = Path.Combine(tempRoot, "plugin-one");
            string pluginOneBinDir = Path.Combine(pluginOneDir, "bin");
            string pluginTwoDir = Path.Combine(tempRoot, "plugin-two");
            string pluginTwoBinDir = Path.Combine(pluginTwoDir, "bin");

            string depOnePath = Path.Combine(pluginOneBinDir, "IsolatedPrivateDep.dll");
            Type depTypeOne = TestPluginAssemblyEmitter.EmitPrivateDependencyAssembly(depOnePath, "IsolatedPrivateDep", "token-one");
            string pluginOnePath = Path.Combine(pluginOneDir, "SamplePluginOne.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(pluginOnePath, "SamplePluginOne", depTypeOne);

            string depTwoPath = Path.Combine(pluginTwoBinDir, "IsolatedPrivateDep.dll");
            Type depTypeTwo = TestPluginAssemblyEmitter.EmitPrivateDependencyAssembly(depTwoPath, "IsolatedPrivateDep", "token-two");
            string pluginTwoPath = Path.Combine(pluginTwoDir, "SamplePluginTwo.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(pluginTwoPath, "SamplePluginTwo", depTypeTwo);

            PluginLoadContext contextOne = new("com.example.one", pluginOnePath);
            PluginLoadContext contextTwo = new("com.example.two", pluginTwoPath);

            _ = contextOne.IsCollectible.Should().BeFalse();
            _ = contextTwo.IsCollectible.Should().BeFalse();

            Assembly assemblyOne = contextOne.LoadFromAssemblyPath(pluginOnePath);
            Assembly assemblyTwo = contextTwo.LoadFromAssemblyPath(pluginTwoPath);

            _ = AssemblyLoadContext.GetLoadContext(assemblyOne).Should().BeSameAs(contextOne);
            _ = AssemblyLoadContext.GetLoadContext(assemblyTwo).Should().BeSameAs(contextTwo);

            Type startupTypeOne = assemblyOne.GetType("SamplePluginOne.ExternalPluginStartup", throwOnError: true)!;
            Type startupTypeTwo = assemblyTwo.GetType("SamplePluginTwo.ExternalPluginStartup", throwOnError: true)!;

            _ = typeof(IPluginStartup).IsAssignableFrom(startupTypeOne).Should().BeTrue();
            _ = typeof(IPluginStartup).IsAssignableFrom(startupTypeTwo).Should().BeTrue();

            Type? abstractionsInterface = startupTypeOne.GetInterface(typeof(IPluginStartup).FullName!);
            _ = abstractionsInterface.Should().BeSameAs(typeof(IPluginStartup));
            _ = AssemblyLoadContext.GetLoadContext(abstractionsInterface!.Assembly).Should().BeSameAs(AssemblyLoadContext.Default);

            Type resolvedDepTypeOne = (Type)startupTypeOne.GetMethod("GetPrivateDependencyType")!.Invoke(null, null)!;
            Type resolvedDepTypeTwo = (Type)startupTypeTwo.GetMethod("GetPrivateDependencyType")!.Invoke(null, null)!;

            _ = AssemblyLoadContext.GetLoadContext(resolvedDepTypeOne.Assembly).Should().BeSameAs(contextOne);
            _ = AssemblyLoadContext.GetLoadContext(resolvedDepTypeTwo.Assembly).Should().BeSameAs(contextTwo);
            _ = resolvedDepTypeOne.Assembly.Should().NotBeSameAs(resolvedDepTypeTwo.Assembly);

            string tokenOne = (string)startupTypeOne.GetMethod("ReadPrivateToken")!.Invoke(null, null)!;
            string tokenTwo = (string)startupTypeTwo.GetMethod("ReadPrivateToken")!.Invoke(null, null)!;
            _ = tokenOne.Should().Be("token-one");
            _ = tokenTwo.Should().Be("token-two");

            ServiceCollection services = [];
            BootstrapOptions bootstrap = new()
            {
                Paths = new PathBootstrapOptions
                {
                    DataDir = Path.Combine(tempRoot, "data"),
                    PluginsDir = tempRoot,
                },
            };

            IReadOnlyList<IPluginStartup> startups = PluginStartupHost.DiscoverAndConfigure(
                services,
                [],
                bootstrap,
                [new ExternalPluginStartupEntry(assemblyOne, "com.example.one", pluginOneDir)]);

            _ = startups.Should().ContainSingle();
            using ServiceProvider provider = services.BuildServiceProvider();
            IPluginHostEnvironment registeredEnv = provider.GetRequiredService<IPluginHostEnvironment>();
            _ = registeredEnv.PluginId.Should().Be("com.example.one");
            _ = registeredEnv.IsExternalPlugin.Should().BeTrue();
            _ = registeredEnv.PluginRootDirectory.Should().Be(pluginOneDir);
            _ = registeredEnv.PluginDataDirectory.Should().Be(Path.Combine(bootstrap.Paths.DataDir, "plugins", "com.example.one"));
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    [Theory]
    [Trait("Member", "Load")]
    [InlineData("StreamActions.Abstractions", true)]
    [InlineData("StreamActions.Web.Abstractions", true)]
    [InlineData("StreamActions.Common", true)]
    [InlineData("Microsoft.Extensions.DependencyInjection.Abstractions", true)]
    [InlineData("Microsoft.AspNetCore.Http.Abstractions", true)]
    [InlineData("System.Text.Json", true)]
    [InlineData("netstandard", true)]
    [InlineData("mscorlib", true)]
    [InlineData("Custom.ThirdParty.Dependency", false)]
    public void IsHostSharedAssembly_ClassifiesHostContractsAndPrivateDependenciesCorrectly(
        string simpleName,
        bool expectedShared)
    {
        bool actual = PluginLoadContext.IsHostSharedAssembly(simpleName);

        _ = actual.Should().Be(expectedShared);
    }
    #endregion

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-plc-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
