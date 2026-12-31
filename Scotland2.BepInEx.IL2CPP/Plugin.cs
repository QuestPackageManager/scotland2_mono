using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Scotland2.BepInEx.Common;
using Scotland2.Mono;

namespace Scotland2.BepInEx.IL2CPP;

[BepInPlugin(HostPlugin.Guid, HostPlugin.Name, HostPlugin.Version)]
public sealed class Plugin : BasePlugin
{
    public override void Load()
    {
        var log = new BepInExLog(Log);
        // Unity's own paths and identifier are only available through assemblies generated for each game.
        var host = new ModloaderHost(log, Paths.GameRootPath, Paths.GameRootPath, Paths.ProcessName);

        var chainloader = IL2CPPChainloader.Instance;
        chainloader.Finished += host.Loader.LateLoadAll;

        NativeModBootstrap.Start<NativeModPlugin>(host, log, Path.Combine(Paths.CachePath, HostPlugin.Name),
            directory => chainloader.LoadPlugins(directory));
    }
}
