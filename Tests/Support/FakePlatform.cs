using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Platform;

namespace Scotland2.Mono.Tests.Support;

/// <summary>A library that exists only in <see cref="FakePlatform"/>.</summary>
internal sealed class FakeLibrary
{
    private readonly Dictionary<string, Delegate> _exports = [];

    public string[] Dependencies { get; init; } = [];
    public string? LoadError { get; init; }
    public bool RefusesUnload { get; init; }

    /// <summary>Names of the entry points called so far, across every library sharing this list.</summary>
    public List<string> Calls { get; init; } = [];

    public FakeLibrary Setup(string? id, string? version, ulong versionLong = 0) => Setup((ref CModInfo info) =>
    {
        info.Id = id is null ? IntPtr.Zero : NativeString.Persist(id);
        info.Version = version is null ? IntPtr.Zero : NativeString.Persist(version);
        info.VersionLong = versionLong;
        Calls.Add($"{id}.setup");
    });

    public FakeLibrary Setup(SetupFunction setup)
    {
        _exports["setup"] = setup;
        return this;
    }

    public FakeLibrary On(string entryPoint, Action action)
    {
        _exports[entryPoint] = new EntryPointFunction(action);
        return this;
    }

    /// <summary>Exports load, late_load and unload functions that record their calls.</summary>
    public FakeLibrary Recording(string name)
    {
        foreach (var entryPoint in new[] { "load", "late_load", "unload" })
            On(entryPoint, () => Calls.Add($"{name}.{entryPoint}"));
        return this;
    }

    public IntPtr Find(string name) =>
        _exports.TryGetValue(name, out var export) ? Marshal.GetFunctionPointerForDelegate(export) : IntPtr.Zero;
}

/// <summary>In-memory operating system loader, and the dependency reader that matches it.</summary>
internal sealed class FakePlatform : INativePlatform, IDependencyReader
{
    private readonly Dictionary<string, FakeLibrary> _libraries = [];
    private readonly List<string?> _open = [null]; // Handle 0 is invalid.

    public string LibraryExtension => ".fake";

    public List<string> Loaded { get; } = [];
    public List<string> Unloaded { get; } = [];

    /// <summary>Creates the file, so directory scanning finds it.</summary>
    public FakeLibrary Add(string directory, string name, FakeLibrary? library = null)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + LibraryExtension), "");
        return _libraries[name + LibraryExtension] = library ?? new FakeLibrary();
    }

    public IntPtr Load(string path)
    {
        var name = Path.GetFileName(path);
        if (!_libraries.TryGetValue(name, out var library))
            throw new NativeLoadException($"{path} not found");
        if (library.LoadError is { } error)
            throw new NativeLoadException(error);

        Loaded.Add(name);
        _open.Add(name);
        return (IntPtr)(_open.Count - 1);
    }

    public bool Unload(IntPtr handle)
    {
        var name = _open[(int)handle] ?? throw new InvalidOperationException("Handle was already unloaded");
        if (_libraries[name].RefusesUnload)
            return false;

        _open[(int)handle] = null;
        Unloaded.Add(name);
        return true;
    }

    /// <summary>Also searches dependencies, as dlsym does.</summary>
    public bool TryGetSymbol(IntPtr handle, string name, out IntPtr address)
    {
        var library = _open[(int)handle] ?? throw new InvalidOperationException("Handle was already unloaded");
        address = Search(library);
        return address != IntPtr.Zero;

        IntPtr Search(string current)
        {
            var own = _libraries[current].Find(name);
            return own != IntPtr.Zero
                ? own
                : _libraries[current].Dependencies.Where(_libraries.ContainsKey).Select(Search)
                    .FirstOrDefault(found => found != IntPtr.Zero);
        }
    }

    public bool AddSearchDirectory(string path) => false;

    public BinaryDependencies Read(string path) => new(_libraries[Path.GetFileName(path)].Dependencies);
}
