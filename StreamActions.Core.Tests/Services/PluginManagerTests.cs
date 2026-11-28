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
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace StreamActions.Core.Tests.Services;

public sealed class PluginManagerTests
{
    private sealed class StubPlugin(
        string id,
        List<string> lifecycleLog,
        bool throwOnShutdown = false,
        bool throwOnInitialize = false) : IPlugin
    {
        public string Id { get; } = id;

        public string Name => this.Id;

        public Version Version { get; } = new(1, 0, 0);

        public IPluginContext? ReceivedContext { get; private set; }

        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            this.ReceivedContext = context;
            lifecycleLog.Add($"init:{this.Id}");
            return throwOnInitialize
                ? throw new InvalidOperationException($"Initialize failed for {this.Id}")
                : ValueTask.CompletedTask;
        }

        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
        {
            lifecycleLog.Add($"shutdown:{this.Id}");
            return throwOnShutdown ? throw new InvalidOperationException($"Shutdown failed for {this.Id}") : ValueTask.CompletedTask;
        }
    }

    private static (IServiceProvider Services, InMemoryEventBus EventBus) CreateDependencies()
    {
        ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        return (services, eventBus);
    }

    #region Constructor

    [Fact]
    [Trait("Member", "PluginManager")]
    public void PluginManagerWhenPluginsIsNullThrowsArgumentNullException()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            Action action = () => _ = new PluginManager(null!, services, eventBus, NullLoggerFactory.Instance);
            _ = action.Should().Throw<ArgumentNullException>();
        }
    }

    [Fact]
    [Trait("Member", "PluginManager")]
    public void PluginManagerWhenConstructedExposesPluginsAndContext()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin plugin = new("core.test", log);

            PluginManager manager = new([plugin], services, eventBus, NullLoggerFactory.Instance);

            _ = manager.Plugins.Should().ContainSingle().Which.Should().BeSameAs(plugin);
            _ = manager.Services.Should().BeSameAs(services);
            _ = manager.EventBus.Should().BeSameAs(eventBus);
            _ = manager.LoggerFactory.Should().BeSameAs(NullLoggerFactory.Instance);
        }
    }

    #endregion

    #region InitializeAllAsync

    [Fact]
    [Trait("Member", "InitializeAllAsync")]
    public async Task InitializeAllAsyncWhenCalledInitializesPluginsInOrder()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin first = new("core.first", log);
            StubPlugin second = new("core.second", log);
            PluginManager manager = new([first, second], services, eventBus, NullLoggerFactory.Instance);

            await manager.InitializeAllAsync(TestContext.Current.CancellationToken);

            _ = log.Should().Equal("init:core.first", "init:core.second");
            _ = first.ReceivedContext.Should().BeSameAs(manager);
            _ = second.ReceivedContext.Should().BeSameAs(manager);
        }
    }

    [Fact]
    [Trait("Member", "InitializeAllAsync")]
    public async Task InitializeAllAsyncWhenCancelledThrowsOperationCanceledException()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin plugin = new("core.first", log);
            PluginManager manager = new([plugin], services, eventBus, NullLoggerFactory.Instance);
            using CancellationTokenSource cts = new();
            await cts.CancelAsync();

            Func<Task> action = async () => await manager.InitializeAllAsync(cts.Token).ConfigureAwait(false);

            _ = await action.Should().ThrowAsync<OperationCanceledException>();
            _ = log.Should().BeEmpty();
        }
    }

    #endregion

    #region ShutdownAllAsync

    [Fact]
    [Trait("Member", "ShutdownAllAsync")]
    public async Task ShutdownAllAsyncWhenCalledShutsDownPluginsInReverseOrder()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin first = new("core.first", log);
            StubPlugin second = new("core.second", log);
            PluginManager manager = new([first, second], services, eventBus, NullLoggerFactory.Instance);

            await manager.ShutdownAllAsync(TestContext.Current.CancellationToken);

            _ = log.Should().Equal("shutdown:core.second", "shutdown:core.first");
        }
    }

    [Fact]
    [Trait("Member", "ShutdownAllAsync")]
    public async Task ShutdownAllAsyncWhenOnePluginThrowsContinuesShuttingDownRemainingPlugins()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin first = new("core.first", log);
            StubPlugin failing = new("core.failing", log, throwOnShutdown: true);
            StubPlugin third = new("core.third", log);
            PluginManager manager = new([first, failing, third], services, eventBus, NullLoggerFactory.Instance);

            Func<Task> action = async () => await manager.ShutdownAllAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);

            _ = await action.Should().NotThrowAsync();
            _ = log.Should().Equal("shutdown:core.third", "shutdown:core.first", "shutdown:core.failing");
        }
    }

    #endregion

    #region GetPlugin

    [Fact]
    [Trait("Member", "GetPlugin")]
    public void GetPluginWhenPluginIdIsNullThrowsArgumentNullException()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            PluginManager manager = new([], services, eventBus, NullLoggerFactory.Instance);

            Action action = () => manager.GetPlugin(null!);

            _ = action.Should().Throw<ArgumentNullException>();
        }
    }

    [Theory]
    [Trait("Member", "GetPlugin")]
    [InlineData("core.alpha")]
    [InlineData("CORE.ALPHA")]
    public void GetPluginWhenPluginExistsReturnsPlugin(string lookupId)
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin plugin = new("core.alpha", log);
            PluginManager manager = new([plugin], services, eventBus, NullLoggerFactory.Instance);

            IPlugin? result = manager.GetPlugin(lookupId);

            _ = result.Should().BeSameAs(plugin);
        }
    }

    [Fact]
    [Trait("Member", "GetPlugin")]
    public void GetPluginWhenPluginDoesNotExistReturnsNull()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            PluginManager manager = new([], services, eventBus, NullLoggerFactory.Instance);

            IPlugin? result = manager.GetPlugin("core.missing");

            _ = result.Should().BeNull();
        }
    }

    #endregion

    #region DeterministicOrderingAndFaultIsolation

    [Fact]
    [Trait("Member", "InitializeAllAsync")]
    public async Task InitializeAllAsyncWhenRegisteredOutOfOrderInitializesByIdAscendingAndShutsDownInReverseOrder()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin zeta = new("plugin.zeta", log);
            StubPlugin alpha = new("plugin.ALPHA", log);
            StubPlugin beta = new("plugin.beta", log);
            PluginManager manager = new([zeta, alpha, beta], services, eventBus, NullLoggerFactory.Instance);

            await manager.InitializeAllAsync(TestContext.Current.CancellationToken);
            await manager.ShutdownAllAsync(TestContext.Current.CancellationToken);

            _ = log.Should().Equal(
                "init:plugin.ALPHA",
                "init:plugin.beta",
                "init:plugin.zeta",
                "shutdown:plugin.zeta",
                "shutdown:plugin.beta",
                "shutdown:plugin.ALPHA");
            _ = manager.InitializedPluginIds.Should().BeEquivalentTo(["plugin.ALPHA", "plugin.beta", "plugin.zeta"]);
            _ = manager.FaultedPlugins.Should().BeEmpty();
        }
    }

    [Fact]
    [Trait("Member", "InitializeAllAsync")]
    public async Task InitializeAllAsyncWhenOnePluginFaultsIsolatesFaultAndInitializesRemainingPlugins()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin alpha = new("core.alpha", log);
            StubPlugin broken = new("core.broken", log, throwOnInitialize: true);
            StubPlugin gamma = new("core.gamma", log);
            PluginManager manager = new([alpha, broken, gamma], services, eventBus, NullLoggerFactory.Instance);

            await manager.InitializeAllAsync(TestContext.Current.CancellationToken);

            _ = log.Should().Equal("init:core.alpha", "init:core.broken", "init:core.gamma");
            _ = manager.InitializedPluginIds.Should().BeEquivalentTo(["core.alpha", "core.gamma"]);
            _ = manager.FaultedPlugins.Should().ContainKey("core.broken");
            _ = manager.FaultedPlugins["core.broken"].Should().BeOfType<InvalidOperationException>();
        }
    }

    #endregion

    #region SecurityPolicyAndTrustEvaluation

    [Fact]
    [Trait("Member", "PluginManager")]
    public void PluginManagerWhenDisableExternalPluginsIsTrueExcludesExternalPluginsEvenWhenAllowUnsignedIsTrue()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin builtIn = new("core.commands", log);
            StubPlugin externalSigned = new("ext.signed", log);
            StubPlugin externalUnsigned = new("ext.unsigned", log);

            IOptions<BootstrapOptions> options = Options.Create(new BootstrapOptions
            {
                Security = new SecurityBootstrapOptions
                {
                    DisableExternalPlugins = true,
                    AllowUnsignedLocalPlugins = true,
                },
            });

            PluginManifestMetadata[] manifests =
            [
                new("ext.signed", "Signed", new Version(1, 0, 0), new Version(1, 0, 0), "Signed.dll", IsUnsigned: false),
                new("ext.unsigned", "Unsigned", new Version(1, 0, 0), new Version(1, 0, 0), "Unsigned.dll", IsUnsigned: true),
            ];

            PluginManager manager = new(
                [builtIn, externalSigned, externalUnsigned],
                services,
                eventBus,
                NullLoggerFactory.Instance,
                options,
                manifests);

            _ = options.Value.Security.EffectiveAllowUnsignedLocalPlugins.Should().BeFalse();
            _ = manager.Plugins.Should().ContainSingle().Which.Id.Should().Be("core.commands");
            _ = manager.GetPlugin("ext.signed").Should().BeNull();
            _ = manager.GetPlugin("ext.unsigned").Should().BeNull();
            _ = manager.TrustMetadata["ext.signed"].IsAllowed.Should().BeFalse();
            _ = manager.TrustMetadata["ext.unsigned"].IsAllowed.Should().BeFalse();
            _ = manager.TrustMetadata["core.commands"].IsAllowed.Should().BeTrue();
        }
    }

    [Fact]
    [Trait("Member", "PluginManager")]
    public void PluginManagerWhenAllowUnsignedLocalPluginsIsFalseRejectsUnsignedAndAllowsSignedExternalPlugins()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin externalSigned = new("ext.signed", log);
            StubPlugin externalUnsigned = new("ext.unsigned", log);

            IOptions<BootstrapOptions> options = Options.Create(new BootstrapOptions
            {
                Security = new SecurityBootstrapOptions
                {
                    DisableExternalPlugins = false,
                    AllowUnsignedLocalPlugins = false,
                },
            });

            PluginManifestMetadata[] manifests =
            [
                new("ext.signed", "Signed", new Version(1, 0, 0), new Version(1, 0, 0), "Signed.dll", IsUnsigned: false),
                new("ext.unsigned", "Unsigned", new Version(1, 0, 0), new Version(1, 0, 0), "Unsigned.dll", IsUnsigned: true),
            ];

            PluginManager manager = new(
                [externalSigned, externalUnsigned],
                services,
                eventBus,
                NullLoggerFactory.Instance,
                options,
                manifests);

            _ = manager.Plugins.Should().ContainSingle().Which.Id.Should().Be("ext.signed");
            _ = manager.TrustMetadata["ext.signed"].IsAllowed.Should().BeTrue();
            _ = manager.TrustMetadata["ext.signed"].IsUnsigned.Should().BeFalse();
            _ = manager.TrustMetadata["ext.unsigned"].IsAllowed.Should().BeFalse();
            _ = manager.TrustMetadata["ext.unsigned"].IsUnsigned.Should().BeTrue();
        }
    }

    [Fact]
    [Trait("Member", "PluginManager")]
    public void PluginManagerWhenAllowUnsignedLocalPluginsIsTrueAllowsUnsignedExternalPluginWithIsUnsignedTrustMetadata()
    {
        (IServiceProvider services, InMemoryEventBus eventBus) = CreateDependencies();
        using (eventBus)
        {
            List<string> log = [];
            StubPlugin externalUnsigned = new("ext.unsigned", log);
            IPlugin dynamicExternal = CreateDynamicExternalPlugin("ext.dynamic");

            IOptions<BootstrapOptions> options = Options.Create(new BootstrapOptions
            {
                Security = new SecurityBootstrapOptions
                {
                    DisableExternalPlugins = false,
                    AllowUnsignedLocalPlugins = true,
                },
            });

            PluginManifestMetadata[] manifests =
            [
                new("ext.unsigned", "Unsigned", new Version(1, 0, 0), new Version(1, 0, 0), "Unsigned.dll", IsUnsigned: true),
            ];

            PluginManager manager = new(
                [externalUnsigned, dynamicExternal],
                services,
                eventBus,
                NullLoggerFactory.Instance,
                options,
                manifests);

            _ = manager.Plugins.Select(static p => p.Id).Should().BeEquivalentTo(["ext.dynamic", "ext.unsigned"]);
            _ = manager.TrustMetadata["ext.unsigned"].IsAllowed.Should().BeTrue();
            _ = manager.TrustMetadata["ext.unsigned"].IsExternal.Should().BeTrue();
            _ = manager.TrustMetadata["ext.unsigned"].IsUnsigned.Should().BeTrue();
            _ = manager.TrustMetadata["ext.dynamic"].IsAllowed.Should().BeTrue();
            _ = manager.TrustMetadata["ext.dynamic"].IsExternal.Should().BeTrue();
            _ = manager.TrustMetadata["ext.dynamic"].IsUnsigned.Should().BeTrue();
        }
    }

    [Theory]
    [Trait("Member", "Evaluate")]
    [InlineData(true, true, true, true, false, false)]
    [InlineData(true, false, true, false, false, true)]
    [InlineData(false, false, true, true, true, false)]
    [InlineData(false, false, true, false, false, true)]
    [InlineData(false, true, true, false, true, true)]
    [InlineData(true, false, false, false, true, false)]
    public void PluginTrustEvaluatorEvaluatesAllPolicyCombinations(
        bool disableExternal,
        bool allowUnsigned,
        bool isExternal,
        bool isSigned,
        bool expectedAllowed,
        bool expectedUnsigned)
    {
        SecurityBootstrapOptions security = new()
        {
            DisableExternalPlugins = disableExternal,
            AllowUnsignedLocalPlugins = allowUnsigned,
        };

        PluginTrustDecision decision = PluginTrustEvaluator.Evaluate(security, isExternal, isSigned);

        _ = decision.IsAllowed.Should().Be(expectedAllowed);
        _ = decision.IsExternal.Should().Be(isExternal);
        _ = decision.IsUnsigned.Should().Be(expectedUnsigned);
    }

    #endregion

    #region NodeTopologyAndShardRouting

    [Fact]
    [Trait("Member", "GetShardForWorkspace")]
    public void DefaultWorkspaceShardRouterDeterministicallyMapsWorkspacesAcrossShardsAndOwnsMatchingShard()
    {
        NodeBootstrapOptions nodeOptions = new()
        {
            InstanceId = "node-shard-2",
            Mode = NodeMode.Source,
            ShardId = 2,
            TotalShards = 5,
        };

        DefaultNodeTopology topology = new(nodeOptions);
        DefaultWorkspaceShardRouter router = new(topology);

        _ = topology.InstanceId.Should().Be("node-shard-2");
        _ = topology.Mode.Should().Be(NodeMode.Source);
        _ = topology.ShardId.Should().Be(2);
        _ = topology.TotalShards.Should().Be(5);

        Guid[] workspaceIds =
        [
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            Guid.Parse("44444444-4444-4444-4444-444444444444"),
            Guid.Parse("55555555-5555-5555-5555-555555555555"),
            Guid.Parse("66666666-6666-6666-6666-666666666666"),
        ];

        foreach (Guid workspaceId in workspaceIds)
        {
            int firstShard = router.GetShardForWorkspace(workspaceId);
            int secondShard = router.GetShardForWorkspace(workspaceId);

            _ = firstShard.Should().Be(secondShard);
            _ = firstShard.Should().BeInRange(0, 4);
            _ = router.IsWorkspaceOwnedByCurrentNode(workspaceId).Should().Be(firstShard == topology.ShardId);
        }
    }

    [Fact]
    [Trait("Member", "ConfigureServices")]
    public void CorePluginStartupRegistersCommandsPluginWithoutDuplicates()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        PluginHostEnvironment env = new("StreamActions.Core", new DefaultNodeTopology(new NodeBootstrapOptions()));
        new CorePluginStartup().ConfigureServices(services, env);

        using ServiceProvider provider = services.BuildServiceProvider();
        IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
        _ = plugins.Where(static p => p is CommandsPlugin).Should().ContainSingle();
    }

    #endregion

    private static IPlugin CreateDynamicExternalPlugin(string pluginId)
    {
        AssemblyName assemblyName = new($"ThirdPartyTestPlugin_{Guid.NewGuid():N}");
        AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);
        ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule("MainModule");
        TypeBuilder typeBuilder = moduleBuilder.DefineType("DynamicExternalPlugin", TypeAttributes.Public | TypeAttributes.Sealed);
        typeBuilder.AddInterfaceImplementation(typeof(IPlugin));

        FieldBuilder idField = typeBuilder.DefineField("_id", typeof(string), FieldAttributes.Private | FieldAttributes.InitOnly);
        ConstructorBuilder ctor = typeBuilder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
        ILGenerator ctorIl = ctor.GetILGenerator();
        ctorIl.Emit(OpCodes.Ldarg_0);
        ctorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        ctorIl.Emit(OpCodes.Ldarg_0);
        ctorIl.Emit(OpCodes.Ldarg_1);
        ctorIl.Emit(OpCodes.Stfld, idField);
        ctorIl.Emit(OpCodes.Ret);

        DefineGetter(typeBuilder, nameof(IPlugin.Id), typeof(string), il =>
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, idField);
            il.Emit(OpCodes.Ret);
        });

        DefineGetter(typeBuilder, nameof(IPlugin.Name), typeof(string), il =>
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, idField);
            il.Emit(OpCodes.Ret);
        });

        DefineGetter(typeBuilder, nameof(IPlugin.Version), typeof(Version), il =>
        {
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Newobj, typeof(Version).GetConstructor([typeof(int), typeof(int), typeof(int)])!);
            il.Emit(OpCodes.Ret);
        });

        DefineValueTaskMethod(typeBuilder, nameof(IPlugin.InitializeAsync), [typeof(IPluginContext), typeof(CancellationToken)]);
        DefineValueTaskMethod(typeBuilder, nameof(IPlugin.ShutdownAsync), [typeof(CancellationToken)]);

        Type createdType = typeBuilder.CreateType();
        return (IPlugin)Activator.CreateInstance(createdType, pluginId)!;
    }

    private static void DefineGetter(TypeBuilder typeBuilder, string propertyName, Type propertyType, Action<ILGenerator> emitBody)
    {
        MethodBuilder getter = typeBuilder.DefineMethod(
            $"get_{propertyName}",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            propertyType,
            Type.EmptyTypes);
        emitBody(getter.GetILGenerator());
        PropertyBuilder property = typeBuilder.DefineProperty(propertyName, PropertyAttributes.None, propertyType, null);
        property.SetGetMethod(getter);
    }

    private static void DefineValueTaskMethod(TypeBuilder typeBuilder, string methodName, Type[] parameterTypes)
    {
        MethodBuilder method = typeBuilder.DefineMethod(
            methodName,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            typeof(ValueTask),
            parameterTypes);
        ILGenerator il = method.GetILGenerator();
        LocalBuilder result = il.DeclareLocal(typeof(ValueTask));
        il.Emit(OpCodes.Ldloca_S, result);
        il.Emit(OpCodes.Initobj, typeof(ValueTask));
        il.Emit(OpCodes.Ldloc_S, result);
        il.Emit(OpCodes.Ret);
    }
}
