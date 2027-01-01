using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Scotland2.Mono.Interop;

/// <summary>Mirrors CMonoHookResult in mono_hook.h.</summary>
internal enum MonoHookResult
{
    Installed,
    Unavailable,
    Unsupported,
    Failed,
}

/// <summary>
/// The managed half of <c>mono_hook.h</c>. Finds MonoMod, and leaves the rest to <c>Scotland2.Mono.Hooks</c>.
/// </summary>
/// <remarks>
/// Native code is the caller, so nothing may throw. Objects are passed as their address, as Mono's C API does. That is safe
/// because Mono does not move objects that are on the stack of a thread.
/// </remarks>
internal static unsafe class MonoHooks
{
    private const string MonoModName = "MonoMod.RuntimeDetour";

    private static readonly object Lock = new();
    private static volatile Bridge? _bridge;

    private sealed class Bridge(Type type)
    {
        public readonly Action<MethodBase, IntPtr, IntPtr> Install =
            Function<Action<MethodBase, IntPtr, IntPtr>>(type, nameof(Install));
        public readonly Func<int, bool> Uninstall = Function<Func<int, bool>>(type, nameof(Uninstall));
        public readonly Action<int, IntPtr, IntPtr> CallOriginal =
            Function<Action<int, IntPtr, IntPtr>>(type, nameof(CallOriginal));

        private static T Function<T>(Type type, string name) where T : Delegate =>
            (T)Delegate.CreateDelegate(typeof(T), type.GetMethod(name)!);
    }

    private sealed class UnavailableException(string message) : Exception(message);

    public static int Install(IntPtr method, IntPtr hook, IntPtr id, IntPtr error)
    {
        try
        {
            GetBridge().Install((MethodBase)FromAddress(method), hook, id);
            return (int)MonoHookResult.Installed;
        }
        catch (Exception ex)
        {
            if (error != IntPtr.Zero)
                // Never freed, because native code may keep it.
                Marshal.WriteIntPtr(error, NativeString.Persist(ex.Message));
            return (int)(ex switch
            {
                UnavailableException => MonoHookResult.Unavailable,
                NotSupportedException => MonoHookResult.Unsupported,
                _ => MonoHookResult.Failed,
            });
        }
    }

    public static byte Uninstall(int id)
    {
        try
        {
            return _bridge is { } bridge && bridge.Uninstall(id) ? (byte)1 : (byte)0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns the exception that the original threw, or null.</summary>
    public static IntPtr CallOriginal(int id, IntPtr args, IntPtr result)
    {
        try
        {
            GetBridge().CallOriginal(id, args, result);
            return IntPtr.Zero;
        }
        catch (Exception ex)
        {
            return ToAddress(ex);
        }
    }

    private static Bridge GetBridge()
    {
        if (_bridge is { } existing)
            return existing;
        // The address of an object means nothing on other runtimes.
        if (Type.GetType("Mono.Runtime") is null)
            throw new UnavailableException("C# methods can only be hooked in games that use Mono");

        // Checks again inside the lock, because another thread may have just made it.
        lock (Lock)
            return _bridge ??= new Bridge(LoadBridge());
    }

    private static Type LoadBridge()
    {
        var monoMod = FindMonoMod();
        using var resource = typeof(MonoHooks).Assembly.GetManifestResourceStream("Scotland2.Mono.Hooks.dll")
                             ?? throw new UnavailableException("this build of Scotland2 is not for games that use Mono");
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);
        // The bridge was built with another version, and the game's may be in a folder that Mono does not search.
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            new AssemblyName(args.Name).Name == MonoModName ? monoMod : null;
        return Assembly.Load(bytes.ToArray()).GetType("Scotland2.Mono.Hooks.HookBridge", true)!;
    }

    private static Assembly FindMonoMod()
    {
        Type hook;
        try
        {
            // It is loaded when something first uses it, which may be this.
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => assembly.GetName().Name == MonoModName) ?? Assembly.Load(MonoModName);
            hook = assembly.GetType("MonoMod.RuntimeDetour.Hook", true)!;
        }
        catch (Exception ex)
        {
            throw new UnavailableException($"MonoMod.RuntimeDetour cannot be loaded: {ex.Message}");
        }

        // MonoMod 22, which BepInEx 6.0.0-be.794 has, and 25 both have this constructor, which the bridge uses.
        if (hook.GetConstructor([typeof(MethodBase), typeof(MethodInfo)]) is null)
            throw new UnavailableException("this version of MonoMod has no Hook(MethodBase, MethodInfo)");
        return hook.Assembly;
    }

#pragma warning disable CS8500 // Takes the address of a reference, which is the point.
    private static object FromAddress(IntPtr address) => *(object*)&address;

    private static IntPtr ToAddress(object value) => *(IntPtr*)&value;
#pragma warning restore CS8500
}
