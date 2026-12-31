using System;
using System.Collections.Generic;
using Scotland2.Mono.Loader;

namespace Scotland2.BepInEx.Common;

/// <summary>
/// Connects a plugin instance, which BepInEx creates, to the native mod it stands for.
/// </summary>
public sealed class NativeModBinding
{
    private static readonly Dictionary<string, NativeModBinding> Bindings = new(StringComparer.OrdinalIgnoreCase);

    private readonly ModLoader _loader;

    private NativeModBinding(ModLoader loader, NativeMod mod)
    {
        _loader = loader;
        Mod = mod;
    }

    public NativeMod Mod { get; }

    internal static void Register(ModLoader loader, BridgeDefinition bridge) =>
        Bindings[bridge.Guid] = new NativeModBinding(loader, bridge.Mod);

    /// <summary>Finds the binding for a plugin GUID.</summary>
    public static NativeModBinding Get(string guid) => Bindings.TryGetValue(guid, out var binding)
        ? binding
        : throw new InvalidOperationException($"{guid} was not created by Scotland2");

    /// <exception cref="InvalidOperationException">
    /// The mod failed. Tells BepInEx, which on IL2CPP then also skips plugins that depend on it.
    /// </exception>
    public void Load()
    {
        _loader.Load(Mod);
        if (!Mod.IsLoaded)
            throw new InvalidOperationException($"{Mod} failed: {Mod.Error}");
    }

    public void LateLoad() => _loader.LateLoad(Mod);
}
