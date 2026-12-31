using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Scotland2.Mono;
using MethodAttributes = Mono.Cecil.MethodAttributes;
using TypeAttributes = Mono.Cecil.TypeAttributes;

namespace Scotland2.BepInEx.Common;

/// <summary>
/// Generates an assembly with one plugin class per native mod.
/// </summary>
/// <remarks>
/// BepInEx identifies a plugin by a class with a [BepInPlugin] attribute, so mods cannot share a class. Each generated class is
/// the equivalent of:
/// <code>
/// [BepInPlugin(guid, name, version)]
/// [BepInDependency("scotland2", HardDependency)]
/// public class Mod0_example : NativeModPlugin { }
/// </code>
/// </remarks>
public static class BridgeAssemblyBuilder
{
    private const string Namespace = "Scotland2.Bridges";

    /// <summary>How much of the SHA-256 hash to use. Short enough for a file name, long enough not to repeat.</summary>
    private const int FingerprintBytes = 8;

    /// <summary>
    /// Writes the assembly to its own folder below <paramref name="cacheDirectory"/>, or reuses an identical one.
    /// </summary>
    /// <param name="baseType">The runtime's NativeModPlugin class, with a parameterless constructor.</param>
    /// <returns>The folder, which contains nothing else.</returns>
    public static string Write(IReadOnlyList<BridgeDefinition> bridges, Type baseType, string cacheDirectory,
        IScotlandLog log)
    {
        var fingerprint = Fingerprint(bridges, baseType);
        var directory = Path.Combine(cacheDirectory, fingerprint);
        DeleteOthers(cacheDirectory, directory, log);

        // .NET cannot load two different assemblies with the same name, so the name must follow the content.
        var assemblyName = $"{Namespace}.{fingerprint}";
        var path = Path.Combine(directory, assemblyName + ".dll");
        if (File.Exists(path))
            return directory;

        Directory.CreateDirectory(directory);
        // Moved into place, so a crash cannot leave a half-written assembly to be reused.
        var temporary = Path.Combine(directory, Guid.NewGuid() + ".tmp");
        using (var assembly = Build(assemblyName, bridges, baseType))
            assembly.Write(temporary);
        File.Move(temporary, path);
        return directory;
    }

    private static AssemblyDefinition Build(string name, IReadOnlyList<BridgeDefinition> bridges,
        Type baseType)
    {
        var assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition(name, new Version(1, 0, 0, 0)), name,
            new ModuleParameters
            {
                Kind = ModuleKind.Dll,
                // To write DependencyFlags, Cecil has to find BepInEx.Core. Its default resolver does not look in BepInEx/core.
                AssemblyResolver = TypeLoader.ReaderParameters.AssemblyResolver,
            });
        var module = assembly.MainModule;

        var baseReference = module.ImportReference(baseType);
        var baseConstructor = module.ImportReference(Constructor(baseType));
        var plugin = module.ImportReference(
            Constructor(typeof(BepInPlugin), typeof(string), typeof(string), typeof(string)));
        var dependency = module.ImportReference(
            Constructor(typeof(BepInDependency), typeof(string), typeof(BepInDependency.DependencyFlags)));

        foreach (var bridge in bridges)
        {
            var type = new TypeDefinition(Namespace, bridge.TypeName,
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed, baseReference);

            var constructor = new MethodDefinition(".ctor",
                MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
                MethodAttributes.RTSpecialName, module.TypeSystem.Void);
            var il = constructor.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, baseConstructor);
            il.Emit(OpCodes.Ret);
            type.Methods.Add(constructor);

            AddAttribute(type, plugin, bridge.Guid, bridge.Name, bridge.Version);
            foreach (var guid in bridge.Dependencies.Prepend(HostPlugin.Guid))
                AddAttribute(type, dependency, guid, BepInDependency.DependencyFlags.HardDependency);

            module.Types.Add(type);
        }

        return assembly;
    }

    private static void AddAttribute(TypeDefinition type, MethodReference constructor, params object[] arguments)
    {
        var attribute = new CustomAttribute(constructor);
        for (var i = 0; i < arguments.Length; i++)
        {
            var value = arguments[i] is Enum flags ? Convert.ToInt32(flags) : arguments[i];
            attribute.ConstructorArguments.Add(
                new CustomAttributeArgument(constructor.Parameters[i].ParameterType, value));
        }

        type.CustomAttributes.Add(attribute);
    }

    private static ConstructorInfo Constructor(Type type, params Type[] parameters) =>
        type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null)
        ?? throw new MissingMethodException(type.FullName, ".ctor");

    /// <summary>Changes whenever the generated assembly would, including when Scotland2 itself is rebuilt.</summary>
    private static string Fingerprint(IReadOnlyList<BridgeDefinition> bridges, Type baseType)
    {
        var text = new StringBuilder()
            .AppendLine(baseType.AssemblyQualifiedName)
            .AppendLine(baseType.Module.ModuleVersionId.ToString());
        foreach (var bridge in bridges)
        {
            // Lengths keep different fields from running together.
            foreach (var field in new[] { bridge.TypeName, bridge.Guid, bridge.Name, bridge.Version }
                         .Concat(bridge.Dependencies))
                text.Append(field.Length).Append(':').Append(field);
            text.AppendLine();
        }

        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
        return BitConverter.ToString(hash, 0, FingerprintBytes).Replace("-", "").ToLowerInvariant();
    }

    private static void DeleteOthers(string cacheDirectory, string current, IScotlandLog log)
    {
        if (!Directory.Exists(cacheDirectory))
            return;

        foreach (var directory in Directory.GetDirectories(cacheDirectory).Where(other => other != current))
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Harmless, because it is never scanned. Expected if another copy of the game is running.
                log.Warn($"Cannot delete old generated plugins in {directory}, will retry next time: {ex.Message}");
            }
        }
    }
}
