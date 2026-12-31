using System;

namespace Scotland2.Mono.Interop;

/// <summary>The paths and handles that the C API reports to mods.</summary>
public sealed class ModloaderEnvironment
{
    public string ModloaderPath { get; set; } = string.Empty;
    public string RootLoadPath { get; set; } = string.Empty;
    public string FilesDir { get; set; } = string.Empty;
    public string ExternalDir { get; set; } = string.Empty;
    public string ApplicationId { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>Empty in Mono games.</summary>
    public string LibIl2CppPath { get; set; } = string.Empty;

    /// <summary>Zero in Mono games.</summary>
    public IntPtr LibIl2CppHandle { get; set; }

    public IntPtr UnityHandle { get; set; }
}
