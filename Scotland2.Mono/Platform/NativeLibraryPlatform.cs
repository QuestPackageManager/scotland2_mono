#if NET6_0_OR_GREATER
using System;
using System.Runtime.InteropServices;

namespace Scotland2.Mono.Platform;

/// <summary>
/// Uses .NET's own loader. Unity's Mono does not have it, see <see cref="PInvokePlatform"/>.
/// </summary>
internal sealed class NativeLibraryPlatform : INativePlatform
{
    // On Windows: search the library's own folder, the game folder, System32 and folders from AddSearchDirectory.
    // Ignored elsewhere.
    private const DllImportSearchPath SearchPath =
        DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories;

    public string LibraryExtension => NativePlatform.LibraryExtension;

    public IntPtr Load(string path)
    {
        try
        {
            return NativeLibrary.Load(path, typeof(NativeLibraryPlatform).Assembly, SearchPath);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            throw new NativeLoadException(ex.Message, ex);
        }
    }

    public bool Unload(IntPtr handle)
    {
        NativeLibrary.Free(handle);
        return true;
    }

    public bool TryGetSymbol(IntPtr handle, string name, out IntPtr address) =>
        NativeLibrary.TryGetExport(handle, name, out address);

    public bool AddSearchDirectory(string path) => NativePlatform.AddSearchDirectory(path);
}
#endif
