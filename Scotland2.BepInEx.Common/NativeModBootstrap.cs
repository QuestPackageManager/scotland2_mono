using System;
using Scotland2.Mono;

namespace Scotland2.BepInEx.Common;

public static class NativeModBootstrap
{
    
    /// <summary>
    /// Opens and sets up all native mods, then has BepInEx start a plugin for each, which calls load. As with any plugin, a mod
    /// whose plugin BepInEx rejects does not run.
    /// </summary>
    /// <typeparam name="pluginBaseType">The runtime's NativeModPlugin class.</typeparam>
    /// <param name="loadPlugins">The chainloader's LoadPlugins method, which loads every plugin in a folder.</param>
    public static void Start<T>(ModloaderHost host, IScotlandLog log, string cacheDirectory,
        Action<string> loadPlugins) =>
        Start(host, log, typeof(T), cacheDirectory, loadPlugins);

    /// <summary>
    /// Opens and sets up all native mods, then has BepInEx start a plugin for each, which calls load. As with any plugin, a mod
    /// whose plugin BepInEx rejects does not run.
    /// </summary>
    /// <param name="pluginBaseType">The runtime's NativeModPlugin class.</param>
    /// <param name="loadPlugins">The chainloader's LoadPlugins method, which loads every plugin in a folder.</param>
    public static void Start(ModloaderHost host, IScotlandLog log, Type pluginBaseType, string cacheDirectory,
        Action<string> loadPlugins)
    {
        host.OpenLibraries();
        host.OpenMods();

        var bridges = BridgeDefinition.CreateAll(host.Loader, log);
        if (bridges.Count == 0)
            return;

        foreach (var bridge in bridges)
            NativeModBinding.Register(host.Loader, bridge);
        loadPlugins(BridgeAssemblyBuilder.Write(bridges, pluginBaseType, cacheDirectory, log));
    }
}