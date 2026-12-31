using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx;
using Scotland2.Mono;
using Scotland2.Mono.Loader;

namespace Scotland2.BepInEx.Common;

/// <summary>The BepInEx plugin that will stand for one native mod.</summary>
public sealed class BridgeDefinition
{
    public const string GuidPrefix = "scotland2.native.";

    /// <summary>BepInEx rejects GUIDs with any of these.</summary>
    private const string InvalidGuidCharacters = "[^a-zA-Z0-9._-]";
    private const string InvalidTypeNameCharacters = "[^a-zA-Z0-9_]";

    private BridgeDefinition(NativeMod mod, string guid, string typeName, IScotlandLog log)
    {
        Mod = mod;
        Guid = guid;
        TypeName = typeName;
        Version = ToBepInExVersion(mod, log);
    }

    public NativeMod Mod { get; }
    public string Guid { get; }
    public string Name => Mod.Id;
    public string Version { get; }
    public string TypeName { get; }

    /// <summary>GUIDs of the bridges of the mods this mod links to.</summary>
    public IReadOnlyList<string> Dependencies { get; private set; } = [];

    /// <summary>Describes a bridge for each usable mod, in load order.</summary>
    public static IReadOnlyList<BridgeDefinition> CreateAll(ModLoader loader, IScotlandLog log)
    {
        // BepInEx sorts plugins without regard to case, so GUIDs must differ by more than that.
        var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bridges = new List<BridgeDefinition>();

        foreach (var mod in loader.Mods.Where(mod => mod.IsLoaded))
        {
            var baseGuid = GuidPrefix + Regex.Replace(mod.Id, InvalidGuidCharacters, "_");
            var guid = baseGuid;
            for (var suffix = 2; !guids.Add(guid); suffix++)
                guid = $"{baseGuid}-{suffix}";

            // The index keeps names unique after replacing characters.
            var typeName = $"Mod{bridges.Count}_{Regex.Replace(mod.Id, InvalidTypeNameCharacters, "_")}";
            bridges.Add(new BridgeDefinition(mod, guid, typeName, log));
        }

        foreach (var bridge in bridges)
            bridge.Dependencies = loader.DependenciesOf(bridge.Mod)
                .Select(dependency => bridges.Find(other => other.Mod == dependency)?.Guid)
                .OfType<string>().ToList();

        return bridges;
    }

    /// <summary>
    /// BepInEx drops plugins whose version it cannot parse. Its own attribute does the parsing, which also accepts 1.2.
    /// </summary>
    private static string ToBepInExVersion(NativeMod mod, IScotlandLog log)
    {
        var version = new BepInPlugin(string.Empty, string.Empty, mod.VersionText.TrimStart('v')).Version;
        if (version is not null)
            return version.ToString();

        log.Warn($"{mod.Id} has an invalid version '{mod.VersionText}', treating it as {NativeMod.DefaultVersion}");
        return NativeMod.DefaultVersion;
    }
}
