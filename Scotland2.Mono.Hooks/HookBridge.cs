using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using MonoMod.RuntimeDetour;

namespace Scotland2.Mono.Hooks;

/// <summary>
/// Makes MonoMod hooks that call native functions. <c>mono_hook.h</c> describes what those see.
/// </summary>
/// <remarks>
/// MonoMod calls a generated method, which calls the native function through a delegate. Mono then takes care of the C
/// calling convention, which its own differs from, and can unwind exceptions through the native code.
/// </remarks>
public static class HookBridge
{
    private sealed class Slot(Delegate native, HookMethods.OriginalCaller callOriginal)
    {
        /// <summary>Calls the native function.</summary>
        public readonly Delegate Native = native;

        public readonly HookMethods.OriginalCaller CallOriginal = callOriginal;

        /// <summary>
        /// Calls the target without this hook. MonoMod only gives it to the replacement, so it is null until that first runs.
        /// </summary>
        public volatile Delegate? Original;

        public Hook? Hook;
    }

    private static readonly object Lock = new();
    private static volatile Slot[] _slots = [];

    /// <summary>The hook that this thread is about to pass without running it, plus one because it is 0 at first.</summary>
    [ThreadStatic] private static int _bypassed;

    /// <param name="target">The method to hook.</param>
    /// <param name="native">The function to call instead.</param>
    /// <param name="idAddress">Where the id of the hook goes, before the hook can first run.</param>
    /// <exception cref="NotSupportedException">This method cannot be hooked.</exception>
    public static void Install(MethodBase target, IntPtr native, IntPtr idAddress)
    {
        if (target.IsAbstract || target.ContainsGenericParameters)
            throw new NotSupportedException($"{target} has no code of its own");
        if (HasSharedCode(target))
            throw new NotSupportedException($"{target} shares its code with other type arguments");

        int id;
        Slot slot;
        MethodInfo replacement;
        lock (Lock)
        {
            id = _slots.Length;
            var methods = new HookMethods(id, target);
            slot = new Slot(Marshal.GetDelegateForFunctionPointer(native, methods.NativeType), methods.MakeOriginalCaller());
            replacement = methods.MakeReplacement();
            // A new array instead of a list, so that hooks can read it without the lock.
            _slots = [.. _slots, slot];
        }

        // The native hook reads its id from here to call the original, and can run as soon as MonoMod installs it.
        Marshal.WriteInt32(idAddress, id);
        // Other threads must see the id and the slot before they can see the hook.
        Thread.MemoryBarrier();
        try
        {
            // TODO: Let mods order hooks by id, priority, before and after. MonoMod 22 takes a HookConfig for that and 25 a
            // DetourConfig, so it needs reflection, and a new function in mono_hook.h. For now the last one installed runs first.
            slot.Hook = new Hook(target, replacement);
        }
        catch (ArgumentException ex) when (target.IsGenericMethod || target.DeclaringType is { IsGenericType: true })
        {
            // MonoMod 25 refuses every instance of a generic method or class.
            throw new NotSupportedException(ex.Message);
        }
    }

    /// <summary>Returns false if the hook is not installed.</summary>
    public static bool Uninstall(int id)
    {
        var slot = _slots[id];
        // If several threads uninstall it at once, only one gets the hook to dispose.
        if (Interlocked.Exchange(ref slot.Hook, null) is not { } hook)
            return false;
        hook.Dispose();
        // MonoMod can reuse its code for another hook.
        slot.Original = null;
        return true;
    }

    /// <summary>
    /// Calls the target without this hook. <paramref name="args"/> points to a pointer to each argument, and
    /// <paramref name="result"/> to where the result goes.
    /// </summary>
    public static void CallOriginal(int id, IntPtr args, IntPtr result)
    {
        // Put back afterwards, in case the target threw before the replacement could reset it, or this is a nested call.
        var previous = _bypassed;
        try
        {
            _slots[id].CallOriginal(args, result);
        }
        finally
        {
            _bypassed = previous;
        }
    }

    /// <summary>Called by the replacement. Returns null if it should call the original.</summary>
    /// <remarks>
    /// Not worth generating as IL: on desktop Mono a hook takes about 55 ns, and 53 ns without this and its slot lookup.
    ///
    /// TODO: Test CLR?
    /// </remarks>
    public static Delegate? Enter(int id, Delegate original)
    {
        var slot = _slots[id];
        // Not after uninstalling it, if the hook was already on its way.
        // != would call Delegate.Equals, which adds about 70 ns.
        if (!ReferenceEquals(slot.Original, original) && slot.Hook is not null)
            slot.Original = original;
        if (_bypassed != id + 1)
            return slot.Native;
        // Only skips the hook once. If the target calls itself, that runs the hook again.
        _bypassed = 0;
        return null;
    }

    /// <summary>
    /// Called by the caller of the original. Returns null if it has to call the target, which then does not run the hook.
    /// </summary>
    public static Delegate? Original(int id)
    {
        var original = _slots[id].Original;
        if (original is null)
            _bypassed = id + 1;
        return original;
    }

    /// <summary>Mono compiles one method for all reference types, which takes the actual ones as a hidden argument.</summary>
    private static bool HasSharedCode(MethodBase target)
    {
        return target.IsGenericMethod && Array.Exists(target.GetGenericArguments(), IsShared)
               || target.DeclaringType is { IsGenericType: true } type && Array.Exists(type.GetGenericArguments(), IsShared);

        static bool IsShared(Type type) =>
            !type.IsValueType || type.IsGenericType && Array.Exists(type.GetGenericArguments(), IsShared);
    }
}
