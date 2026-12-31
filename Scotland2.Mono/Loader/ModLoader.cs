using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Platform;
using Interop_MatchType = Scotland2.Mono.Interop.MatchType;
using MatchType = Scotland2.Mono.Interop.MatchType;

namespace Scotland2.Mono.Loader;

/// <summary>
/// Opens native libraries and mods, and takes the mods through setup, load and late_load.
/// </summary>
/// <remarks>
/// Lifecycle methods belong on one thread, normally Unity's main thread. Queries are safe from any thread, because mods may
/// use the C API from their own.
/// </remarks>
public sealed class ModLoader
{
    private enum Stage
    {
        None,
        SetUp,
        Load,
        LateLoad,
    }

    private readonly IScotlandLog _log;
    private readonly INativePlatform _platform;
    private readonly IDependencyReader _dependencyReader;

    // Replaced, never modified, so other threads can read it without a lock.
    private volatile NativeMod[] _nativeObjects = [];
    private Stage _stage;

    public ModLoader(IScotlandLog log, INativePlatform? platform = null, IDependencyReader? dependencyReader = null)
    {
        _log = log;
        _platform = platform ?? NativePlatform.Create();
        _dependencyReader = dependencyReader ?? new BinaryDependencyReader();
    }

    /// <summary>Raised when <see cref="Phase"/>, <see cref="LibsOpened"/> or <see cref="ModsOpened"/> changes.</summary>
    public event Action? StateChanged;

    /// <summary>Every library and mod that was attempted, in load order, including failures.</summary>
    public IReadOnlyList<NativeMod> All => _nativeObjects;

    /// <summary>The mods, without libraries, in load order.</summary>
    public IEnumerable<NativeMod> Mods => _nativeObjects.Where(mod => mod.Kind == ModKind.Mod);

    /// <summary>The current phase. Like upstream, it is not reset when a phase ends.</summary>
    public LoadPhase Phase { get; private set; }

    public bool LibsOpened { get; private set; }
    public bool ModsOpened { get; private set; }

    /// <summary>Whether a mod folder existed but could not be read.</summary>
    public bool Failed { get; private set; }

    /// <summary>Opens every library in a folder. Their entry points are not called.</summary>
    public void OpenLibraries(string directory)
    {
        ChangeState(() => Phase = LoadPhase.Libs);
        OpenDirectory(directory, ModKind.Library);
        ChangeState(() => LibsOpened = true);
    }

    /// <summary>Opens every mod in a folder, then calls setup on each.</summary>
    public void OpenMods(string directory)
    {
        ChangeState(() => Phase = LoadPhase.Mods);
        OpenDirectory(directory, ModKind.Mod);

        Enter(Stage.SetUp);
        foreach (var mod in Mods.ToList())
            Advance(mod, Stage.SetUp);

        ChangeState(() => ModsOpened = true);
        _log.Info($"Opened {Mods.Count(mod => mod.IsLoaded)} of {Mods.Count()} mods");
    }

    /// <summary>Calls load on one mod.</summary>
    public void Load(NativeMod mod)
    {
        Enter(Stage.Load);
        Advance(mod, Stage.Load);
    }

    /// <summary>Calls late_load on one mod, after load if that has not run yet.</summary>
    public void LateLoad(NativeMod mod)
    {
        Enter(Stage.LateLoad);
        Advance(mod, Stage.LateLoad);
    }

    /// <summary>Calls load on every mod that has not had it yet.</summary>
    public void LoadAll()
    {
        foreach (var mod in Mods.ToList())
            Load(mod);
    }

    /// <summary>Calls late_load on every mod that has had load. Mods that nothing loaded are left alone.</summary>
    public void LateLoadAll()
    {
        foreach (var mod in Mods.Where(mod => mod.State == ModState.Loaded).ToList())
            LateLoad(mod);
    }

    /// <summary>Finds a loaded library or mod.</summary>
    public NativeMod? Find(ModQuery query, Interop_MatchType matchType) =>
        _nativeObjects.FirstOrDefault(mod => mod.IsLoaded && query.Matches(mod, matchType));

    /// <summary>The loaded libraries and mods that <paramref name="mod"/> links to directly.</summary>
    public IEnumerable<NativeMod> DependenciesOf(NativeMod mod) =>
        _nativeObjects.Where(other => other != mod && other.IsLoaded && mod.Binary.DependsOn(other.Binary));

    /// <summary>
    /// Brings a mod as far through its lifecycle as the loader currently is, so the caller can use it right away.
    /// </summary>
    public LoadResult Require(ModQuery query, Interop_MatchType matchType)
    {
        var mod = _nativeObjects.FirstOrDefault(candidate =>
            candidate.State != ModState.Unloaded && query.Matches(candidate, matchType));
        if (mod is null)
            return LoadResult.NotFound;

        // TODO: On BepInEx, this also loads mods whose plugin BepInEx rejected, which should not run. The loader does not know
        // about plugins, so the host needs a way to refuse. Upstream scotland2 has no such case.
        Advance(mod, _stage);
        return mod.IsLoaded ? LoadResult.Loaded : LoadResult.Failed;
    }

    /// <summary>
    /// Unloads a mod. Returns true if it is gone or never existed.
    /// </summary>
    /// <remarks>Refuses if the mod is running or something still links to it, since either would crash the game.</remarks>
    public bool Unload(ModQuery query, Interop_MatchType matchType)
    {
        var mod = _nativeObjects.FirstOrDefault(candidate => candidate.IsOpen && query.Matches(candidate, matchType));
        if (mod is null)
            return true;

        if (mod.IsExecuting)
        {
            _log.Error($"Cannot unload {mod.Id} while it is running");
            return false;
        }

        var dependents = _nativeObjects.Where(other => other != mod && other.IsOpen && other.Binary.DependsOn(mod.Binary))
            .Select(other => other.Id).ToList();
        if (dependents.Count <= 0) return mod.Unload();
        
        _log.Error($"Cannot unload {mod.Id}, it is used by {string.Join(", ", dependents)}");
        return false;

    }

    /// <summary>Adds a folder to search for mod dependencies. Only Windows supports this at runtime.</summary>
    public bool AddSearchDirectory(string directory)
    {
        if (_platform.AddSearchDirectory(Path.GetFullPath(directory)))
            return true;

        _log.Warn($"Cannot add {directory} to the library search path");
        return false;
    }

    private void OpenDirectory(string directory, ModKind kind)
    {
        if (!Directory.Exists(directory))
        {
            _log.Info($"{directory} does not exist, nothing to load from it");
            return;
        }

        List<NativeBinary> binaries;
        try
        {
            binaries = Directory.GetFiles(directory)
                .Where(path => string.Equals(Path.GetExtension(path), _platform.LibraryExtension,
                    StringComparison.OrdinalIgnoreCase))
                .Where(path => !_nativeObjects.Any(mod => mod.IsOpen && mod.Binary.FilePath == Path.GetFullPath(path)))
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(ReadBinary)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error($"Cannot read {directory}: {ex.Message}");
            Failed = true;
            return;
        }

        var sorted = TopologicalPluginSorter.Sort(binaries, out var unordered);
        if (unordered.Count > 0)
            _log.Warn($"Circular dependency, load order is a guess for: {string.Join(", ", unordered)}");

        foreach (var binary in sorted)
            _nativeObjects = [.. _nativeObjects, Open(binary, kind)];
    }

    private NativeBinary ReadBinary(string path)
    {
        try
        {
            return new NativeBinary(path, _dependencyReader.Read(path));
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            // Still try to load it: the operating system may accept what the parser does not, and gives a better error.
            _log.Warn($"Load order may be wrong. {ex.Message}");
            return new NativeBinary(path, BinaryDependencies.None);
        }
    }

    private NativeMod Open(NativeBinary binary, ModKind kind)
    {
        try
        {
            var module = NativeModule.Open(_platform, binary.FilePath);
            _log.Info($"Opened {binary.Name}");
            return new NativeMod(_log, binary, kind, module, IsInherited);
        }
        catch (NativeLoadException ex)
        {
            _log.Error($"Cannot open {binary.Name}: {ex.Message}");
            return new NativeMod(_log, binary, kind, ex.Message);
        }
    }

#if GAME_WINDOWS
    /// <summary>Windows only finds symbols of the library itself.</summary>
    private static bool IsInherited(string entryPoint, IntPtr address) => false;
#else
    /// <summary>
    /// On Linux and macOS, looking up a symbol also searches the library's dependencies. A mod without a load function that
    /// links to a mod with one would otherwise get, and run, the other mod's.
    /// </summary>
    private bool IsInherited(string entryPoint, IntPtr address) =>
        address != IntPtr.Zero && _nativeObjects.Any(mod => mod.GetSymbol(entryPoint) == address);
#endif

    private void Enter(Stage stage)
    {
        if (_stage < stage)
            _stage = stage;
    }

    private void Advance(NativeMod mod, Stage stage)
    {
        // Only dependencies that opened. If one did not, the operating system has already decided whether this mod can run.
        if (mod.IsLoaded && _nativeObjects.FirstOrDefault(other => other != mod && other is { IsOpen: true, State: ModState.Failed } &&
                mod.Binary.DependsOn(other.Binary)) is { } failed)
        {
            mod.Fail($"it depends on {failed.Id}, which failed");
            return;
        }

        if (stage >= Stage.SetUp)
            mod.SetUp();
        if (stage >= Stage.Load)
            mod.Load();
        if (stage >= Stage.LateLoad)
            mod.LateLoad();
    }

    private void ChangeState(Action change)
    {
        change();
        StateChanged?.Invoke();
    }
}
