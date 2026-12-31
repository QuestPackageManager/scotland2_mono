using System;
using System.IO;
using System.Linq;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Platform;

namespace Scotland2.Mono;

/// <summary>
/// Everything a plugin framework needs to run native mods. Expects this layout in the game folder:
/// <code>
/// Native/Scotland2/sl2.dll     the C API (libsl2.so, libsl2.dylib)
/// Native/Scotland2/Libs/       shared libraries
/// Native/Scotland2/Plugins/    mods
/// </code>
/// </summary>
public sealed class ModloaderHost
{
    private readonly IScotlandLog _log;
    private readonly INativePlatform _platform;
    private readonly string _gameRoot;

    /// <param name="gameRoot">Folder containing the game. On macOS, the one that contains Game.app.</param>
    /// <param name="externalDir">Folder where mods may store data.</param>
    public ModloaderHost(IScotlandLog log, string gameRoot, string externalDir, string applicationId,
        INativePlatform? platform = null, IDependencyReader? dependencyReader = null)
    {
        _log = log;
        _platform = platform ?? NativePlatform.Create();
        _gameRoot = Path.GetFullPath(gameRoot);
        NativeDirectory = Path.Combine(_gameRoot, "Native", "Scotland2");
        Loader = new ModLoader(log, _platform, dependencyReader);

        BindApi(externalDir, applicationId);
    }

    public ModLoader Loader { get; }

    public string NativeDirectory { get; }
    public string LibrariesDirectory => Path.Combine(NativeDirectory, "Libs");
    public string ModsDirectory => Path.Combine(NativeDirectory, "Plugins");

    public void OpenLibraries() => Loader.OpenLibraries(LibrariesDirectory);

    /// <summary>Opens the mods and calls setup on each.</summary>
    public void OpenMods() => Loader.OpenMods(ModsDirectory);

    private void BindApi(string externalDir, string applicationId)
    {
        var extension = _platform.LibraryExtension;
        var sl2Path = Path.Combine(NativeDirectory, NativePlatform.Sl2Name);

        // Only IL2CPP games have GameAssembly.
        var il2Cpp = FindGameLibrary("GameAssembly" + extension);
        var unity = FindGameLibrary("UnityPlayer" + extension);

        var environment = new ModloaderEnvironment
        {
            ModloaderPath = sl2Path,
            SourcePath = sl2Path,
            RootLoadPath = NativeDirectory,
            FilesDir = NativeDirectory,
            ExternalDir = externalDir,
            ApplicationId = applicationId,
            LibIl2CppPath = il2Cpp ?? string.Empty,
            LibIl2CppHandle = OpenGameLibrary(il2Cpp),
            UnityHandle = OpenGameLibrary(unity),
        };

        try
        {
            Sl2Binding.Bind(_platform, sl2Path, Loader, environment, _log);
        }
        catch (NativeLoadException ex)
        {
            // Mods that do not use the C API still work.
            _log.Error($"The modloader C API is unavailable, mods that need it will not load. {ex.Message}");
        }
    }

#if GAME_MACOS
    /// <summary>The game root is the folder that contains Game.app, and the library is inside the app.</summary>
    private string? FindGameLibrary(string name) => Directory.GetDirectories(_gameRoot, "*.app")
        .Select(app => Path.Combine(app, "Contents", "Frameworks", name)).FirstOrDefault(File.Exists);
#else
    private string? FindGameLibrary(string name)
    {
        var path = Path.Combine(_gameRoot, name);
        return File.Exists(path) ? path : null;
    }
#endif

    /// <summary>The game has these loaded already, so this only looks up the handle.</summary>
    private IntPtr OpenGameLibrary(string? path)
    {
        if (path is null)
            return IntPtr.Zero;

        try
        {
            return _platform.Load(path);
        }
        catch (NativeLoadException ex)
        {
            _log.Warn($"No handle for {Path.GetFileName(path)}: {ex.Message}");
            return IntPtr.Zero;
        }
    }
}
