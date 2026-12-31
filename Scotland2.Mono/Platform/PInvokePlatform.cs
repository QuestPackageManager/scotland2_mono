// .NET 6 games use NativeLibraryPlatform. Debug builds keep this for them too, so it can be tested on macOS.
#if !NET6_0_OR_GREATER || DEBUG
using System;
using System.Runtime.InteropServices;
#if GAME_WINDOWS
using System.ComponentModel;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.LibraryLoader;
#endif

namespace Scotland2.Mono.Platform;

/// <summary>
/// Calls the operating system directly, for Unity's Mono, which has no <c>NativeLibrary</c>.
/// </summary>
#if GAME_WINDOWS
#pragma warning disable CA1416 // This build only runs on Windows.
internal sealed unsafe class PInvokePlatform : INativePlatform
{
    private const LOAD_LIBRARY_FLAGS Flags =
        LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_SEARCH_DEFAULT_DIRS;

    public string LibraryExtension => NativePlatform.LibraryExtension;

    public IntPtr Load(string path)
    {
        fixed (char* pathPointer = path)
        {
            var module = PInvoke.LoadLibraryEx(new PCWSTR(pathPointer), default, Flags);
            if (module.IsNull)
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error());
                throw new NativeLoadException($"{error.Message} (error {error.NativeErrorCode})", error);
            }

            return (IntPtr)module.Value;
        }
    }

    public bool Unload(IntPtr handle) => PInvoke.FreeLibrary(new HMODULE((void*)handle));

    public bool TryGetSymbol(IntPtr handle, string name, out IntPtr address)
    {
        var nativeName = Marshal.StringToHGlobalAnsi(name);
        try
        {
            address = PInvoke.GetProcAddress(new HMODULE((void*)handle), new PCSTR((byte*)nativeName));
            return address != IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(nativeName);
        }
    }

    public bool AddSearchDirectory(string path) => NativePlatform.AddSearchDirectory(path);
}
#pragma warning restore CA1416
#else
internal sealed class PInvokePlatform : INativePlatform
{
#if GAME_MACOS
    private const string Library = "/usr/lib/libSystem.B.dylib";
#else
    private const string Library = "libdl.so.2";
#endif

    private const int RTLD_NOW = 2;

    public string LibraryExtension => NativePlatform.LibraryExtension;

    public IntPtr Load(string path)
    {
        var handle = dlopen(path, RTLD_NOW);
        return handle != IntPtr.Zero
            ? handle
            : throw new NativeLoadException(Marshal.PtrToStringAnsi(dlerror()) ?? "dlopen failed without a message");
    }

    public bool Unload(IntPtr handle) => dlclose(handle) == 0;

    public bool TryGetSymbol(IntPtr handle, string name, out IntPtr address)
    {
        address = dlsym(handle, name);
        return address != IntPtr.Zero;
    }

    public bool AddSearchDirectory(string path) => NativePlatform.AddSearchDirectory(path);

    [DllImport(Library)] private static extern IntPtr dlopen(string path, int flags);
    [DllImport(Library)] private static extern int dlclose(IntPtr handle);
    [DllImport(Library)] private static extern IntPtr dlsym(IntPtr handle, string name);
    [DllImport(Library)] private static extern IntPtr dlerror();
}
#endif
#endif
