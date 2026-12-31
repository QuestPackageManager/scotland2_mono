using System;
using System.Runtime.InteropServices;

namespace Scotland2.Mono.Interop;

// Mirrors scotland2/modloader.h. Every type here is blittable on purpose: with [MarshalAs(LPStr)] strings, the runtime frees
// the pointers a mod writes into CModInfo. Those are normally string literals, so that aborts the process.
//
// sl2.c asserts the same sizes and offsets against the real header at compile time.

[StructLayout(LayoutKind.Sequential)]
internal struct CModInfo
{
    public IntPtr Id;
    public IntPtr Version;
    public ulong VersionLong;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CLoadFailed
{
    public IntPtr Failure;
    public IntPtr Path;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CModResult
{
    public CModInfo Info;
    public IntPtr Path;
    public IntPtr Handle;
}

/// <summary>CModResults and CLoadResults, which differ only in element type.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CArray
{
    public IntPtr Array;
    public UIntPtr Size;
}

[StructLayout(LayoutKind.Explicit)]
internal struct CLoadResult
{
    // Result is 4 bytes, but the pointers in the union are aligned to 8.
    private const int UnionOffset = 8;

    [FieldOffset(0)] public LoadResult Result;
    [FieldOffset(UnionOffset)] public CModResult Loaded;
    [FieldOffset(UnionOffset)] public CLoadFailed Failed;
}

/// <summary>How a mod is looked up. Mirrors CMatchType.</summary>
public enum MatchType
{
    Strict,
    IdOnly,
    IdVersion,
    IdVersionLong,

    /// <summary>The file name of the library, such as libsl2.so.</summary>
    ObjectName,
}

/// <summary>Mirrors CLoadPhase.</summary>
public enum LoadPhase
{
    None,
    Libs,

    /// <summary>Never used on desktop, where there is no early mods folder.</summary>
    EarlyMods,
    Mods,
}

/// <summary>Mirrors CLoadResultEnum.</summary>
public enum LoadResult
{
    NotFound,
    Failed,
    Loaded,
}

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void SetupFunction(ref CModInfo info);

/// <summary>Signature of load, late_load and unload.</summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void EntryPointFunction();
