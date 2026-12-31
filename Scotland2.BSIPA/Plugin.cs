using IPA;
using IPA.Loader;
using IPA.Utilities;
using JetBrains.Annotations;
using Scotland2.Mono;
using IpaLogger = IPA.Logging.Logger;

namespace Scotland2.BSIPA;

[Plugin(RuntimeOptions.DynamicInit), NoEnableDisable]
internal class Plugin
{
    private readonly ModloaderHost _host;

    // BSIPA calls the constructor marked [Init] first, then the methods marked [Init].
    [Init]
    public Plugin(IpaLogger ipaLogger, PluginMetadata pluginMetadata)
    {
        ipaLogger.Info($"{pluginMetadata.Name} {pluginMetadata.HVersion}");

        _host = new ModloaderHost(new IpaLog(ipaLogger), UnityGame.InstallPath, UnityGame.UserDataPath, "Beat Saber");
        _host.OpenLibraries();
    }

    [Init]
    [UsedImplicitly]
    public void OnApplicationStart() => _host.OpenMods();

    /// <summary>Runs after every BSIPA plugin is initialized, so mods can safely use the game and other plugins.</summary>
    [OnEnable]
    [UsedImplicitly]
    public void OnEnable()
    {
        _host.Loader.LoadAll();
        _host.Loader.LateLoadAll();
    }
}
