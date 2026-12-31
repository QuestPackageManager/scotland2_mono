using System.IO;
using BepInEx;
using BepInEx.Unity.Mono;
using BepInEx.Unity.Mono.Bootstrap;
using Scotland2.BepInEx.Common;
using Scotland2.Mono;
using UnityEngine;

namespace Scotland2.BepInEx.Mono;

[BepInPlugin(HostPlugin.Guid, HostPlugin.Name, HostPlugin.Version)]
public sealed class Plugin : BaseUnityPlugin
{
    private void Awake()
    {
        var log = new BepInExLog(Logger);
        var host = new ModloaderHost(log, Paths.GameRootPath, Application.persistentDataPath, Application.identifier);

        NativeModBootstrap.Start<NativeModPlugin>(host, log,
            Path.Combine(Paths.CachePath, HostPlugin.Name), directory => UnityChainloader.Instance.LoadPlugins(directory));
    }
}
