using System;

namespace Scotland2.Mono.Platform;

/// <summary>
/// The operating system's native library loader.
/// </summary>
public interface INativePlatform
{
    /// <summary>File extension of native libraries, including the dot.</summary>
    string LibraryExtension { get; }

    /// <summary>
    /// Loads a library, or returns the existing handle if it is already loaded.
    /// </summary>
    /// <param name="path">Absolute path to the library.</param>
    /// <exception cref="NativeLoadException">The library could not be loaded.</exception>
    IntPtr Load(string path);

    /// <summary>Releases a handle returned by <see cref="Load"/>.</summary>
    bool Unload(IntPtr handle);

    /// <summary>Finds an exported symbol. Returns false if it does not exist.</summary>
    bool TryGetSymbol(IntPtr handle, string name, out IntPtr address);

    /// <summary>
    /// Adds a directory to search for dependencies of libraries loaded later.
    /// Returns false where the operating system does not allow this at runtime.
    /// </summary>
    bool AddSearchDirectory(string path);
}

/// <summary>A native library could not be loaded.</summary>
public sealed class NativeLoadException : Exception
{
    public NativeLoadException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
