using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Platform;

namespace Scotland2.Mono.Interop;

/// <summary>Mirrors Sl2Api in sl2_bind.h.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Sl2Api
{
    public const uint CurrentVersion = 2;

    public uint Version;
    public uint Size;

    public IntPtr Path;
    public IntPtr RootLoadPath;
    public IntPtr FilesDir;
    public IntPtr ExternalDir;
    public IntPtr ApplicationId;
    public IntPtr SourcePath;
    public IntPtr LibIl2CppPath;

    public IntPtr Jvm;
    public IntPtr LibIl2CppHandle;
    public IntPtr UnityHandle;

    public IntPtr GetFailed;
    public IntPtr GetMod;
    public IntPtr ForceUnload;
    public IntPtr GetLoaded;
    public IntPtr GetAll;
    public IntPtr FreeResults;
    public IntPtr RequireMod;
    public IntPtr AddLibraryPath;

    public IntPtr MonoHookInstall;
    public IntPtr MonoHookUninstall;
    public IntPtr MonoHookCallOriginal;
}

/// <summary>
/// Connects the native sl2 library to a <see cref="ModLoader"/>, so mods linking to sl2 reach it.
/// </summary>
public sealed class Sl2Binding : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte GetFailedCallback();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetModCallback(ref CModInfo info, int matchType, out CModResult result);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ForceUnloadCallback(ref CModInfo info, int matchType);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetArrayCallback(out CArray results);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeResultsCallback(ref CArray results);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RequireModCallback(ref CModInfo info, int matchType);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte AddLibraryPathCallback(IntPtr path);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MonoHookInstallCallback(IntPtr method, IntPtr hook, IntPtr id, IntPtr error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte MonoHookUninstallCallback(int id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MonoHookCallOriginalCallback(int id, IntPtr args, IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int BindFunction(ref Sl2Api api);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int UnbindFunction(IntPtr api);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetStateFunction(int phase, byte libs, byte earlyMods, byte lateMods);

    // Functions that sl2 exports for this class, see sl2_bind.h.
    private const string BindName = "sl2_bind";
    private const string SetStateName = "sl2_set_state";

    // sl2 holds raw pointers to these. The garbage collector does not know that, so a static reference must.
    private static readonly HashSet<Sl2Binding> Active = [];

    private readonly List<Delegate> _callbacks = [];
    private readonly ModLoader _loader;
    private readonly SetStateFunction _setState;
    private readonly UnbindFunction _unbind;

    private Sl2Binding(NativeModule sl2, ModLoader loader, ModloaderEnvironment environment, IScotlandLog log)
    {
        _loader = loader;
        var bind = Require<BindFunction>(sl2, BindName);
        _unbind = Require<UnbindFunction>(sl2, BindName);
        _setState = Require<SetStateFunction>(sl2, SetStateName);

        var api = new ModloaderApi(loader, log);
        var table = new Sl2Api
        {
            Version = Sl2Api.CurrentVersion,
            Size = (uint)Marshal.SizeOf<Sl2Api>(),
            Path = NativeString.Persist(environment.ModloaderPath),
            RootLoadPath = NativeString.Persist(environment.RootLoadPath),
            FilesDir = NativeString.Persist(environment.FilesDir),
            ExternalDir = NativeString.Persist(environment.ExternalDir),
            ApplicationId = NativeString.Persist(environment.ApplicationId),
            SourcePath = NativeString.Persist(environment.SourcePath),
            LibIl2CppPath = NativeString.Persist(environment.LibIl2CppPath),
            LibIl2CppHandle = environment.LibIl2CppHandle,
            UnityHandle = environment.UnityHandle,
            GetFailed = Pointer<GetFailedCallback>(api.GetFailed),
            GetMod = Pointer<GetModCallback>(api.GetMod),
            ForceUnload = Pointer<ForceUnloadCallback>(api.ForceUnload),
            GetLoaded = Pointer<GetArrayCallback>(api.GetLoaded),
            GetAll = Pointer<GetArrayCallback>(api.GetAll),
            FreeResults = Pointer<FreeResultsCallback>(api.FreeResults),
            RequireMod = Pointer<RequireModCallback>(api.RequireMod),
            AddLibraryPath = Pointer<AddLibraryPathCallback>(api.AddLibraryPath),
            MonoHookInstall = Pointer<MonoHookInstallCallback>(MonoHooks.Install),
            MonoHookUninstall = Pointer<MonoHookUninstallCallback>(MonoHooks.Uninstall),
            MonoHookCallOriginal = Pointer<MonoHookCallOriginalCallback>(MonoHooks.CallOriginal),
        };

        if (bind(ref table) == 0)
            throw new NativeLoadException($"{sl2.Path} is from a different version of Scotland2");
    }

    /// <summary>
    /// Loads sl2 and binds it. Must happen before any mod is opened, so that mods linking to sl2 find this copy.
    /// </summary>
    /// <exception cref="NativeLoadException">sl2 is missing, unloadable or from another version.</exception>
    public static Sl2Binding Bind(INativePlatform platform, string sl2Path, ModLoader loader,
        ModloaderEnvironment environment, IScotlandLog log)
    {
        var binding = new Sl2Binding(NativeModule.Open(platform, sl2Path), loader, environment, log);
        lock (Active)
            Active.Add(binding);

        loader.StateChanged += binding.PublishState;
        binding.PublishState();
        return binding;
    }

    /// <summary>Disconnects sl2. It stays loaded, and its functions return empty results.</summary>
    public void Dispose()
    {
        _loader.StateChanged -= PublishState;
        _unbind(IntPtr.Zero);
        lock (Active)
            Active.Remove(this);
    }

    private void PublishState() =>
        _setState((int)_loader.Phase, _loader.LibsOpened ? (byte)1 : (byte)0, 0, _loader.ModsOpened ? (byte)1 : (byte)0);

    private static T Require<T>(NativeModule sl2, string name) where T : Delegate =>
        sl2.GetFunction<T>(name) ?? throw new NativeLoadException($"{sl2.Path} does not export {name}");

    private IntPtr Pointer<T>(T callback) where T : Delegate
    {
        _callbacks.Add(callback);
        return Marshal.GetFunctionPointerForDelegate(callback);
    }
}
