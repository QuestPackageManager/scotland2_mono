using System;
using System.Runtime.InteropServices;

namespace Scotland2.Mono.Platform;

/// <summary>
/// An open native library that cannot be used after it is unloaded.
/// </summary>
/// <remarks>
/// Deliberately has no finalizer. Native code may keep pointers into a library that managed code no longer references, so
/// only an explicit <see cref="Unload"/> may close it.
/// </remarks>
public sealed class NativeModule
{
    private readonly INativePlatform _platform;
    private IntPtr _handle;

    private NativeModule(INativePlatform platform, IntPtr handle, string path)
    {
        _platform = platform;
        _handle = handle;
        Path = path;
    }

    public string Path { get; }

    public bool IsOpen => _handle != IntPtr.Zero;

    /// <exception cref="ObjectDisposedException">The module was unloaded.</exception>
    public IntPtr Handle => IsOpen ? _handle : throw new ObjectDisposedException(Path);

    /// <exception cref="NativeLoadException">The library could not be loaded.</exception>
    public static NativeModule Open(INativePlatform platform, string path)
    {
        var handle = platform.Load(path);
        return handle != IntPtr.Zero
            ? new NativeModule(platform, handle, path)
            : throw new NativeLoadException($"The platform returned a null handle for {path}");
    }

    /// <summary>Returns the address of an exported symbol, or zero if it does not exist.</summary>
    public IntPtr GetSymbol(string name) =>
        _platform.TryGetSymbol(Handle, name, out var address) ? address : IntPtr.Zero;

    /// <summary>Returns an exported function, or null if it does not exist.</summary>
    public T? GetFunction<T>(string name) where T : Delegate
    {
        var address = GetSymbol(name);
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    /// <summary>
    /// Unloads the library. Every function obtained from it becomes invalid. Returns false if the platform refused, in
    /// which case the module stays open. Unloading twice does nothing.
    /// </summary>
    public bool Unload()
    {
        if (!IsOpen)
            return true;
        if (!_platform.Unload(_handle))
            return false;

        _handle = IntPtr.Zero;
        return true;
    }
}
