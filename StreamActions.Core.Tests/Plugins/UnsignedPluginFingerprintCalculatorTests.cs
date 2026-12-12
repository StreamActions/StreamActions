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
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using Xunit;

namespace StreamActions.Core.Tests.Plugins;

public sealed class UnsignedPluginFingerprintCalculatorTests
{
    #region Compute

    [Fact]
    [Trait("Member", "Compute")]
    public void ComputeWhenNoUnsignedPluginsReturnsNull()
    {
        string? emptyResult = UnsignedPluginFingerprintCalculator.Compute([]);
        _ = emptyResult.Should().BeNull();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        PluginManager manager = new([], services, eventBus, NullLoggerFactory.Instance);

        string? managerResult = UnsignedPluginFingerprintCalculator.Compute(manager);
        _ = managerResult.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "Compute")]
    public void ComputeIsDeterministicAcrossOrderingAndCase()
    {
        UnsignedPluginDescriptor[] orderA =
        [
            new("Community.PluginB", "2.0.0", "ABCDEF"),
            new("community.plugina", "1.0.0", "123456"),
        ];
        UnsignedPluginDescriptor[] orderB =
        [
            new("COMMUNITY.PLUGINA", "1.0.0", "123456"),
            new("community.pluginb", "2.0.0", "abcdef"),
        ];

        string? hashA = UnsignedPluginFingerprintCalculator.Compute(orderA);
        string? hashB = UnsignedPluginFingerprintCalculator.Compute(orderB);

        _ = hashA.Should().NotBeNullOrWhiteSpace();
        _ = hashA!.Length.Should().Be(64);
        _ = hashA.Should().MatchRegex("^[0-9a-f]{64}$");
        _ = hashA.Should().Be(hashB);

        UnsignedPluginDescriptor[] changed =
        [
            new("community.plugina", "1.0.1", "123456"),
            new("community.pluginb", "2.0.0", "abcdef"),
        ];
        string? hashChanged = UnsignedPluginFingerprintCalculator.Compute(changed);
        _ = hashChanged.Should().NotBe(hashA);
    }

    [Fact]
    [Trait("Member", "Compute")]
    public void ComputeFromPluginManagerOnlyIncludesAllowedUnsignedPlugins()
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        IOptions<BootstrapOptions> bootstrap = Options.Create(new BootstrapOptions
        {
            Security = new SecurityBootstrapOptions
            {
                DisableExternalPlugins = false,
                AllowUnsignedLocalPlugins = true,
            },
        });

        StubExternalPlugin unsignedPlugin = new("ext.unsigned", new Version(1, 2, 0));
        StubExternalPlugin signedPlugin = new("ext.signed", new Version(1, 0, 0));
        PluginManifestMetadata[] manifests =
        [
            new("ext.unsigned", "Unsigned", new Version(1, 2, 0), new Version(1, 0, 0), "ext.dll", IsUnsigned: true),
            new("ext.signed", "Signed", new Version(1, 0, 0), new Version(1, 0, 0), "signed.dll", IsUnsigned: false),
        ];

        PluginManager manager = new(
            [unsignedPlugin, signedPlugin],
            services,
            eventBus,
            NullLoggerFactory.Instance,
            bootstrap,
            manifests);

        Dictionary<string, string> digests = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ext.unsigned"] = "deadbeef",
            ["ext.signed"] = "cafebabe",
        };

        string? fromManager = UnsignedPluginFingerprintCalculator.Compute(manager, digests);
        string? expected = UnsignedPluginFingerprintCalculator.Compute([new("ext.unsigned", "1.2.0", "deadbeef")]);

        _ = fromManager.Should().NotBeNull();
        _ = fromManager.Should().Be(expected);
    }

    #endregion

    #region GetLatestSnapshotAsync

    [Fact]
    [Trait("Member", "GetLatestSnapshotAsync")]
    public async Task AddStreamActionsCoreRegistersNullPluginRepositoryUpdateScannerReturningEmptySnapshot()
    {
        ServiceCollection services = new();
        IConfiguration config = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(config);

        await using ServiceProvider provider = services.BuildServiceProvider();
        IPluginRepositoryUpdateScanner scanner = provider.GetRequiredService<IPluginRepositoryUpdateScanner>();

        _ = scanner.Should().BeOfType<NullPluginRepositoryUpdateScanner>();
        PluginUpdateAvailabilitySnapshot snapshot = await scanner.GetLatestSnapshotAsync(TestContext.Current.CancellationToken);
        _ = snapshot.AvailableUpdates.Should().BeEmpty();
        _ = snapshot.LastCheckedAtUtc.Should().BeNull();
    }

    #endregion

    private sealed class StubExternalPlugin(string id, Version version) : IPlugin
    {
        public string Id { get; } = id;

        public string Name => this.Id;

        public Version Version { get; } = version;

        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
