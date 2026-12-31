using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Scotland2.Mono.Loader;

namespace Scotland2.Mono.Interop;

/// <summary>
/// The managed half of the C API. <c>sl2.c</c> forwards each modloader_* call to a method here.
/// </summary>
/// <remarks>
/// Native code is the caller, so nothing may throw: an exception cannot unwind through native frames.
/// </remarks>
internal sealed class ModloaderApi(ModLoader loader, IScotlandLog log)
{
    public byte GetFailed() => Guard(nameof(GetFailed), () => ToByte(loader.Failed));

    public void GetMod(ref CModInfo info, int matchType, out CModResult result)
    {
        var query = ToQuery(info);
        result = Guard(nameof(GetMod),
            () => loader.Find(query, (MatchType)matchType) is { } mod ? ToResult(mod) : default);
    }

    public byte ForceUnload(ref CModInfo info, int matchType)
    {
        var query = ToQuery(info);
        return Guard(nameof(ForceUnload), () => ToByte(loader.Unload(query, (MatchType)matchType)));
    }

    public void GetLoaded(out CArray results) =>
        results = Guard(nameof(GetLoaded), () => ToArray(loader.All.Where(mod => mod.IsLoaded).Select(ToResult)));

    /// <remarks>The header has no function to free this array, so it leaks, as it does upstream.</remarks>
    public void GetAll(out CArray results) =>
        results = Guard(nameof(GetAll), () => ToArray(loader.All.Where(mod => mod.State != ModState.Unloaded)
            .Select(mod => mod.IsLoaded
                ? new CLoadResult { Result = LoadResult.Loaded, Loaded = ToResult(mod) }
                : new CLoadResult
                {
                    Result = LoadResult.Failed,
                    Failed = new CLoadFailed
                    {
                        Failure = NativeString.Persist(mod.Error ?? "unknown error"),
                        Path = NativeString.Persist(mod.Binary.FilePath),
                    },
                })));

    /// <summary>Frees an array from <see cref="GetLoaded"/>. Its strings are pooled and stay valid.</summary>
    public void FreeResults(ref CArray results)
    {
        Marshal.FreeHGlobal(results.Array);
        results = default;
    }

    public int RequireMod(ref CModInfo info, int matchType)
    {
        var query = ToQuery(info);
        return Guard(nameof(RequireMod), () => (int)loader.Require(query, (MatchType)matchType), (int)LoadResult.Failed);
    }

    public byte AddLibraryPath(IntPtr path) => Guard(nameof(AddLibraryPath), () =>
    {
        var directory = NativeString.Read(path);
        return ToByte(!string.IsNullOrEmpty(directory) && loader.AddSearchDirectory(directory!));
    });

    private T Guard<T>(string name, Func<T> body, T fallback = default!)
    {
        try
        {
            return body();
        }
        catch (Exception ex)
        {
            log.Error($"{name} failed: {ex}");
            return fallback;
        }
    }

    private static byte ToByte(bool value) => value ? (byte)1 : (byte)0;

    private static ModQuery ToQuery(in CModInfo info) =>
        new(NativeString.Read(info.Id), NativeString.Read(info.Version), info.VersionLong);

    private static CModResult ToResult(NativeMod mod) => new()
    {
        Info = new CModInfo
        {
            Id = NativeString.Persist(mod.Id),
            Version = NativeString.Persist(mod.VersionText),
            VersionLong = mod.VersionLong,
        },
        Path = NativeString.Persist(mod.Binary.FilePath),
        Handle = mod.Handle,
    };

    private static unsafe CArray ToArray<T>(IEnumerable<T> items) where T : unmanaged
    {
        var list = items.ToList();
        if (list.Count == 0)
            return default;

        var array = (T*)Marshal.AllocHGlobal(list.Count * sizeof(T));
        for (var i = 0; i < list.Count; i++)
            array[i] = list[i];
        return new CArray { Array = (IntPtr)array, Size = (UIntPtr)list.Count };
    }
}
