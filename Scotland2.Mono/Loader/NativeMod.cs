using System;
using System.IO;
using System.Threading;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Platform;

namespace Scotland2.Mono.Loader;

public enum ModKind
{
    /// <summary>A shared dependency. Opened, but its entry points are never called.</summary>
    Library,
    Mod,
}

public enum ModState
{
    Opened,
    SetUp,
    Loaded,
    LateLoaded,
    Unloaded,

    /// <summary>The library could not be opened, an entry point threw, or a dependency failed. See <see cref="NativeMod.Error"/>.</summary>
    Failed,
}

/// <summary>
/// A native mod or library, and how far through its lifecycle it is.
/// </summary>
/// <remarks>
/// Each entry point runs at most once, whoever asks. An access violation in a mod still ends the process: no managed handler
/// can recover from that.
/// </remarks>
public sealed class NativeMod
{
    /// <summary>The version of a mod that has not been set up.</summary>
    public const string DefaultVersion = "0.0.0";

    // Functions that mods may export, see scotland2/modloader.h.
    private const string SetupName = "setup";
    private const string LoadName = "load";
    private const string LateLoadName = "late_load";
    private const string UnloadName = "unload";

    private readonly IScotlandLog _log;
    private readonly NativeModule? _module;
    private readonly SetupFunction? _setup;
    private readonly EntryPointFunction? _load;
    private readonly EntryPointFunction? _lateLoad;
    private readonly EntryPointFunction? _unload;

    private int _setupCalled;
    private int _loadCalled;
    private int _lateLoadCalled;
    private int _executing;

    /// <summary>Creates an opened mod.</summary>
    /// <param name="isInherited">
    /// Says whether an address found for an entry point really belongs to another library. See <see cref="ModLoader"/>.
    /// </param>
    internal NativeMod(IScotlandLog log, NativeBinary binary, ModKind kind, NativeModule module,
        Func<string, IntPtr, bool> isInherited) : this(log, binary, kind)
    {
        _module = module;
        State = ModState.Opened;

        if (kind == ModKind.Library)
            return;

        T? Find<T>(string name) where T : Delegate =>
            isInherited(name, module.GetSymbol(name)) ? null : module.GetFunction<T>(name);

        _setup = Find<SetupFunction>(SetupName);
        _load = Find<EntryPointFunction>(LoadName);
        _lateLoad = Find<EntryPointFunction>(LateLoadName);
        _unload = Find<EntryPointFunction>(UnloadName);
    }

    /// <summary>Creates a mod that could not be opened.</summary>
    internal NativeMod(IScotlandLog log, NativeBinary binary, ModKind kind, string error) : this(log, binary, kind)
    {
        State = ModState.Failed;
        Error = error;
    }

    private NativeMod(IScotlandLog log, NativeBinary binary, ModKind kind)
    {
        _log = log;
        Binary = binary;
        Kind = kind;
        Id = Path.GetFileNameWithoutExtension(binary.FilePath);
        VersionText = DefaultVersion;
    }

    public NativeBinary Binary { get; }
    public ModKind Kind { get; }
    public ModState State { get; private set; }

    /// <summary>Why the mod failed, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>The id the mod gave in setup. Until then, the file name without its extension.</summary>
    public string Id { get; private set; }

    /// <summary>The version exactly as the mod gave it.</summary>
    public string VersionText { get; private set; }

    public ulong VersionLong { get; private set; }

    /// <summary>Whether the library is in memory. A mod that failed in an entry point still is.</summary>
    public bool IsOpen => _module is { IsOpen: true };

    /// <summary>Whether the mod is usable: open and not failed.</summary>
    public bool IsLoaded => IsOpen && State != ModState.Failed;

    /// <summary>Whether one of the mod's entry points is on the stack right now.</summary>
    public bool IsExecuting => Volatile.Read(ref _executing) > 0;

    /// <exception cref="ObjectDisposedException">The mod is not open.</exception>
    public IntPtr Handle => _module?.Handle ?? throw new ObjectDisposedException(Binary.Name);

    internal IntPtr GetSymbol(string name) => IsOpen ? _module!.GetSymbol(name) : IntPtr.Zero;

    internal void SetUp() => RunOnce(ref _setupCalled, SetupName, ModState.SetUp, _setup is null ? null : RunSetup);

    internal void Load() => RunOnce(ref _loadCalled, LoadName, ModState.Loaded, _load is null ? null : _load.Invoke);

    internal void LateLoad() =>
        RunOnce(ref _lateLoadCalled, LateLoadName, ModState.LateLoaded, _lateLoad is null ? null : _lateLoad.Invoke);

    /// <summary>Calls the mod's unload function and closes the library.</summary>
    internal bool Unload()
    {
        if (!IsOpen)
            return true;

        if (_unload is not null && IsLoaded)
            Run(UnloadName, _unload.Invoke);

        if (!_module!.Unload())
        {
            _log.Error($"The operating system refused to unload {Id}");
            return false;
        }

        State = ModState.Unloaded;
        _log.Info($"Unloaded {Id}");
        return true;
    }

    /// <summary>Marks the mod as failed. None of its entry points run after this.</summary>
    internal void Fail(string error, Exception? exception = null)
    {
        State = ModState.Failed;
        Error = error;
        _log.Error($"{Id} failed: {exception?.ToString() ?? error}");
    }

    private void RunOnce(ref int called, string name, ModState next, Action? entryPoint)
    {
        if (Kind == ModKind.Library || !IsLoaded || Interlocked.Exchange(ref called, 1) != 0)
            return;

        if (entryPoint is null)
            _log.Debug($"{Id} has no {name} function");
        else if (!Run(name, entryPoint))
            return;

        // A mod can ask for itself to be advanced from inside an entry point, so never move backwards.
        if (State < next)
            State = next;
    }

    private bool Run(string name, Action entryPoint)
    {
        _log.Debug($"Calling {name} in {Id}");
        Interlocked.Increment(ref _executing);
        try
        {
            entryPoint();
            return true;
        }
        catch (Exception ex)
        {
            Fail($"{name} threw {ex.GetType().Name}: {ex.Message}", ex);
            return false;
        }
        finally
        {
            Interlocked.Decrement(ref _executing);
        }
    }

    private void RunSetup()
    {
        // The mod may read or keep the defaults, so they must outlive the call.
        var info = new CModInfo
        {
            Id = NativeString.Persist(Id),
            Version = NativeString.Persist(VersionText),
        };
        _setup!(ref info);

        var id = NativeString.Read(info.Id);
        if (string.IsNullOrWhiteSpace(id))
            _log.Warn($"{Binary.Name} set no id, using {Id}");
        else
            Id = id!;

        VersionText = NativeString.Read(info.Version) ?? string.Empty;
        VersionLong = info.VersionLong;
    }

    public override string ToString() => $"{Id} {VersionText}";
}
