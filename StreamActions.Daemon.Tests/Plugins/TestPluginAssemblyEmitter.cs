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

using Microsoft.Extensions.DependencyInjection;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;

namespace StreamActions.Daemon.Tests.Plugins;

/// <summary>
/// Emits real compiled .NET PE assemblies and <c>.saplugin</c> packages for isolated <c>PluginLoadContext</c>
/// and <c>StartupPluginLoader</c> tests using built-in <see cref="PersistedAssemblyBuilder"/>.
/// </summary>
internal static class TestPluginAssemblyEmitter
{
    /// <summary>
    /// Shared JSON serializer options for test manifest generation.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>
    /// Emits a private dependency assembly containing a <c>Marker</c> type with a <c>GetToken()</c> method.
    /// </summary>
    /// <param name="outputPath">The destination <c>.dll</c> file path.</param>
    /// <param name="assemblyName">The assembly simple name.</param>
    /// <param name="tokenValue">The string literal returned by <c>GetToken()</c>.</param>
    /// <returns>The emitted <see cref="Type"/> metadata from the persisted assembly builder.</returns>
    public static Type EmitPrivateDependencyAssembly(
        string outputPath,
        string assemblyName,
        string tokenValue = "private-dep-ok")
    {
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        PersistedAssemblyBuilder assemblyBuilder = new(
            new AssemblyName(assemblyName),
            typeof(object).Assembly);
        ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule($"{assemblyName}.dll");

        TypeBuilder markerType = moduleBuilder.DefineType(
            $"{assemblyName}.Marker",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit);

        MethodBuilder getTokenMethod = markerType.DefineMethod(
            "GetToken",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(string),
            Type.EmptyTypes);

        ILGenerator il = getTokenMethod.GetILGenerator();
        il.Emit(OpCodes.Ldstr, tokenValue);
        il.Emit(OpCodes.Ret);

        Type createdType = markerType.CreateType();
        assemblyBuilder.Save(outputPath);
        return createdType;
    }

    /// <summary>
    /// Emits a real plugin entry assembly implementing <see cref="IPluginStartup"/> and optionally referencing a private dependency type.
    /// </summary>
    /// <param name="outputPath">The destination <c>.dll</c> file path.</param>
    /// <param name="assemblyName">The assembly simple name.</param>
    /// <param name="privateDependencyMarkerType">Optional private dependency type whose <c>GetToken()</c> method will be invoked.</param>
    public static void EmitPluginStartupAssembly(
        string outputPath,
        string assemblyName,
        Type? privateDependencyMarkerType = null)
    {
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        PersistedAssemblyBuilder assemblyBuilder = new(
            new AssemblyName(assemblyName),
            typeof(object).Assembly);
        ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule($"{assemblyName}.dll");

        TypeBuilder startupType = moduleBuilder.DefineType(
            $"{assemblyName}.ExternalPluginStartup",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            typeof(object),
            [typeof(IPluginStartup)]);

        ConstructorBuilder ctor = startupType.DefineConstructor(
            MethodAttributes.Public,
            CallingConventions.Standard,
            Type.EmptyTypes);
        ILGenerator ctorIl = ctor.GetILGenerator();
        ctorIl.Emit(OpCodes.Ldarg_0);
        ctorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        ctorIl.Emit(OpCodes.Ret);

        MethodInfo interfaceMethod = typeof(IPluginStartup).GetMethod(nameof(IPluginStartup.ConfigureServices))!;
        MethodBuilder configureMethod = startupType.DefineMethod(
            nameof(IPluginStartup.ConfigureServices),
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            typeof(void),
            [typeof(IServiceCollection), typeof(IPluginHostEnvironment)]);

        ILGenerator il = configureMethod.GetILGenerator();

        MethodInfo? depGetToken = privateDependencyMarkerType?.GetMethod("GetToken", BindingFlags.Public | BindingFlags.Static);
        if (depGetToken is not null)
        {
            il.Emit(OpCodes.Call, depGetToken);
            il.Emit(OpCodes.Pop);
        }

        ConstructorInfo descriptorCtor = typeof(ServiceDescriptor).GetConstructor([typeof(Type), typeof(object)])!;
        MethodInfo getTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!;
        MethodInfo listAdd = typeof(ICollection<ServiceDescriptor>).GetMethod(nameof(ICollection<>.Add), [typeof(ServiceDescriptor)])!;

        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldtoken, typeof(IPluginHostEnvironment));
        il.Emit(OpCodes.Call, getTypeFromHandle);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Newobj, descriptorCtor);
        il.Emit(OpCodes.Callvirt, listAdd);
        il.Emit(OpCodes.Ret);

        startupType.DefineMethodOverride(configureMethod, interfaceMethod);

        if (privateDependencyMarkerType is not null && depGetToken is not null)
        {
            MethodBuilder getPrivateAssemblyType = startupType.DefineMethod(
                "GetPrivateDependencyType",
                MethodAttributes.Public | MethodAttributes.Static,
                typeof(Type),
                Type.EmptyTypes);
            ILGenerator typeIl = getPrivateAssemblyType.GetILGenerator();
            typeIl.Emit(OpCodes.Ldtoken, privateDependencyMarkerType);
            typeIl.Emit(OpCodes.Call, getTypeFromHandle);
            typeIl.Emit(OpCodes.Ret);

            MethodBuilder readPrivateToken = startupType.DefineMethod(
                "ReadPrivateToken",
                MethodAttributes.Public | MethodAttributes.Static,
                typeof(string),
                Type.EmptyTypes);
            ILGenerator tokenIl = readPrivateToken.GetILGenerator();
            tokenIl.Emit(OpCodes.Call, depGetToken);
            tokenIl.Emit(OpCodes.Ret);
        }

        _ = startupType.CreateType();
        assemblyBuilder.Save(outputPath);
    }

    /// <summary>
    /// Creates a <c>.saplugin</c> ZIP archive in memory containing <c>plugin.json</c> and a compiled entry assembly.
    /// </summary>
    /// <param name="manifest">The plugin package manifest.</param>
    /// <param name="entryAssemblyBytes">The compiled entry assembly PE bytes.</param>
    /// <param name="additionalEntries">Optional additional archive entries keyed by relative forward-slash path.</param>
    /// <returns>The <c>.saplugin</c> archive bytes.</returns>
    public static byte[] CreatePackageArchiveBytes(
        PluginPackageManifest manifest,
        byte[] entryAssemblyBytes,
        IReadOnlyDictionary<string, byte[]>? additionalEntries = null)
    {
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, _jsonOptions);
        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(zip, "plugin.json", manifestBytes);
            WriteZipEntry(zip, manifest.EntryAssembly, entryAssemblyBytes);

            if (additionalEntries is not null)
            {
                foreach (KeyValuePair<string, byte[]> extra in additionalEntries)
                {
                    WriteZipEntry(zip, extra.Key, extra.Value);
                }
            }
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Writes a single entry into a <see cref="ZipArchive"/>.
    /// </summary>
    /// <param name="archive">The target archive.</param>
    /// <param name="entryPath">The relative entry path.</param>
    /// <param name="content">The entry payload bytes.</param>
    private static void WriteZipEntry(ZipArchive archive, string entryPath, byte[] content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(entryPath);
        using Stream stream = entry.Open();
        stream.Write(content, 0, content.Length);
    }
}
