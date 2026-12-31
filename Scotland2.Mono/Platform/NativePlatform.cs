using System;
using System.Runtime.InteropServices;

namespace Scotland2.Mono.Platform;

/// <summary>What this build is for. GameTarget in Directory.Build.props chooses the platform.</summary>
public static class NativePlatform
{
#if GAME_WINDOWS
    /// <summary>Games running under Wine or Proton are Windows processes, and load .dll files.</summary>
    internal const string LibraryExtension = ".dll";

    internal const string Sl2Name = "sl2.dll";
    private const string Name = "Windows";
    private static readonly OSPlatform System = OSPlatform.Windows;
#elif GAME_MACOS
    internal const string LibraryExtension = ".dylib";
    internal const string Sl2Name = "libsl2.dylib";
    private const string Name = "macOS";
    private static readonly OSPlatform System = OSPlatform.OSX;
#elif GAME_LINUX
    internal const string LibraryExtension = ".so";
    internal const string Sl2Name = "libsl2.so";
    private const string Name = "Linux";
    private static readonly OSPlatform System = OSPlatform.Linux;
#endif

    /// <summary>Creates the platform for the current runtime.</summary>
    /// <exception cref="PlatformNotSupportedException">This build is for another operating system.</exception>
    public static INativePlatform Create()
    {
        if (!RuntimeInformation.IsOSPlatform(System))
            throw new PlatformNotSupportedException(
                $"This is Scotland2 for {Name} games, but the game runs on {RuntimeInformation.OSDescription}. " +
                "Install the package for the platform of the game.");

#if NET6_0_OR_GREATER
        return new NativeLibraryPlatform();
#else
        return new PInvokePlatform();
#endif
    }

#if GAME_WINDOWS
#pragma warning disable CA1416 // This build only runs on Windows.
    internal static unsafe bool AddSearchDirectory(string path) => Windows.Win32.PInvoke.AddDllDirectory(path) != null;
#pragma warning restore CA1416
#else
    /// <summary>
    /// Linux and macOS read their search path once, at process start. Setting LD_LIBRARY_PATH now would do nothing.
    /// </summary>
    internal static bool AddSearchDirectory(string path) => false;
#endif
}
