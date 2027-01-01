using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;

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
    private delegate void OriginalCaller(IntPtr args, IntPtr result);

    private sealed class Slot(MethodBase target)
    {
        public readonly MethodBase Target = target;

        /// <summary>What MonoMod calls instead of the target.</summary>
        public DynamicMethod Replacement = null!;

        /// <summary>Calls the native function.</summary>
        public Delegate Native = null!;

        /// <summary>
        /// Calls the target without this hook. MonoMod only gives it to the replacement, so it is null until that first runs.
        /// </summary>
        public volatile Delegate? Original;

        public OriginalCaller CallOriginal = null!;
        public IDisposable? Hook;
    }

    private static readonly object Lock = new();
    private static readonly Dictionary<Type, Type> Twins = new();
    private static volatile Slot[] _slots = [];
    private static ModuleBuilder? _module;

    /// <summary>The hook that this thread is about to pass without running it, plus one because it is 0 at first.</summary>
    [ThreadStatic] private static int _bypassed;

    /// <param name="hookConstructor">MonoMod's Hook(MethodBase, MethodInfo).</param>
    /// <param name="target">The method to hook.</param>
    /// <param name="native">The function to call instead.</param>
    /// <param name="idAddress">Where the id of the hook goes, before the hook can first run.</param>
    /// <exception cref="NotSupportedException">This method cannot be hooked.</exception>
    public static void Install(ConstructorInfo hookConstructor, MethodBase target, IntPtr native, IntPtr idAddress)
    {
        if (target.IsAbstract || target.ContainsGenericParameters)
            throw new NotSupportedException($"{target} has no code of its own");
        if (HasSharedCode(target))
            throw new NotSupportedException($"{target} shares its code with other type arguments");

        int id;
        Slot slot;
        lock (Lock)
        {
            id = _slots.Length;
            slot = Prepare(id, target, native);
            _slots = [.. _slots, slot];
        }

        Marshal.WriteInt32(idAddress, id);
        Thread.MemoryBarrier();
        try
        {
            slot.Hook = (IDisposable)hookConstructor.Invoke([target, slot.Replacement]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // MonoMod 25 refuses every instance of a generic method or class.
            if (ex.InnerException is ArgumentException && (target.IsGenericMethod || target.DeclaringType is { IsGenericType: true }))
                throw new NotSupportedException(ex.InnerException.Message);
            throw ex.InnerException;
        }
    }

    /// <summary>Returns false if the hook is not installed.</summary>
    public static bool Uninstall(int id)
    {
        var slot = _slots[id];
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
    public static Delegate? Enter(int id, Delegate original)
    {
        var slot = _slots[id];
        // Not after uninstalling it, if the hook was already on its way.
        if (slot.Original != original && slot.Hook is not null)
            slot.Original = original;
        if (_bypassed != id + 1)
            return slot.Native;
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

    private static Slot Prepare(int id, MethodBase target, IntPtr native)
    {
        var args = new List<Type>();
        if (!target.IsStatic)
            args.Add(target.DeclaringType!.IsValueType ? target.DeclaringType.MakeByRefType() : target.DeclaringType);
        foreach (var parameter in target.GetParameters())
            args.Add(parameter.ParameterType);
        var result = target is MethodInfo method ? method.ReturnType : typeof(void);

        var rawArgs = args.ConvertAll(Raw).ToArray();
        var rawResult = Raw(result);
        var nativeType = NativeDelegate("Native" + id, rawResult, rawArgs);
        var originalType = Expression.GetDelegateType([.. args, result]);
        return new Slot(target)
        {
            Native = Marshal.GetDelegateForFunctionPointer(native, nativeType),
            Replacement = MakeReplacement(id, originalType, args, rawArgs, result, rawResult, nativeType),
            CallOriginal = MakeOriginalCaller(id, target, originalType, args, result, rawResult),
        };
    }

    private static DynamicMethod MakeReplacement(int id, Type originalType, List<Type> args, Type[] rawArgs, Type result, Type rawResult, Type nativeType)
    {
        var parameters = new List<Type> { originalType };
        parameters.AddRange(args);
        var method = new DynamicMethod("native_hook_" + id, result, parameters.ToArray(), typeof(HookBridge).Module, true);
        var il = method.GetILGenerator();
        var native = il.DeclareLocal(nativeType);
        var bypass = il.DefineLabel();

        il.Emit(OpCodes.Ldc_I4, id);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(HookBridge).GetMethod(nameof(Enter))!);
        il.Emit(OpCodes.Castclass, nativeType);
        il.Emit(OpCodes.Stloc, native);
        il.Emit(OpCodes.Ldloc, native);
        il.Emit(OpCodes.Brfalse, bypass);

        il.Emit(OpCodes.Ldloc, native);
        for (var i = 0; i < rawArgs.Length; i++)
        {
            il.Emit(OpCodes.Ldarga, (short)(i + 1));
            il.Emit(OpCodes.Ldobj, rawArgs[i]);
        }
        // An unmanaged calli would do without the delegate, but Mono passes it structs wrong.
        il.Emit(OpCodes.Callvirt, nativeType.GetMethod("Invoke")!);
        if (rawResult != result)
        {
            var raw = il.DeclareLocal(rawResult);
            il.Emit(OpCodes.Stloc, raw);
            il.Emit(OpCodes.Ldloca, raw);
            il.Emit(OpCodes.Ldobj, result);
        }
        il.Emit(OpCodes.Ret);

        il.MarkLabel(bypass);
        il.Emit(OpCodes.Ldarg_0);
        for (var i = 0; i < args.Count; i++)
            il.Emit(OpCodes.Ldarg, (short)(i + 1));
        il.Emit(OpCodes.Callvirt, originalType.GetMethod("Invoke")!);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static OriginalCaller MakeOriginalCaller(int id, MethodBase target, Type originalType, List<Type> args, Type result, Type rawResult)
    {
        var method = new DynamicMethod("native_hook_original_" + id, typeof(void), new[] { typeof(IntPtr), typeof(IntPtr) }, typeof(HookBridge).Module, true);
        var il = method.GetILGenerator();
        var original = il.DeclareLocal(originalType);
        var direct = il.DefineLabel();
        var done = il.DefineLabel();
        Action loadArgs = () =>
        {
            for (var i = 0; i < args.Count; i++)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i * IntPtr.Size);
                il.Emit(OpCodes.Add);
                il.Emit(OpCodes.Ldind_I);
                // A pointer to a variable cannot be the operand of ldobj.
                if (args[i].IsByRef)
                    il.Emit(OpCodes.Ldind_I);
                else
                    il.Emit(OpCodes.Ldobj, args[i]);
            }
        };

        il.Emit(OpCodes.Ldc_I4, id);
        il.Emit(OpCodes.Call, typeof(HookBridge).GetMethod(nameof(Original))!);
        il.Emit(OpCodes.Castclass, originalType);
        il.Emit(OpCodes.Stloc, original);
        il.Emit(OpCodes.Ldloc, original);
        il.Emit(OpCodes.Brfalse, direct);

        il.Emit(OpCodes.Ldloc, original);
        loadArgs();
        il.Emit(OpCodes.Callvirt, originalType.GetMethod("Invoke")!);
        il.Emit(OpCodes.Br, done);

        il.MarkLabel(direct);
        loadArgs();
        if (target is ConstructorInfo)
            il.Emit(OpCodes.Call, (ConstructorInfo)target);
        else
            il.Emit(OpCodes.Call, (MethodInfo)target);

        il.MarkLabel(done);
        if (result != typeof(void))
        {
            var value = il.DeclareLocal(result);
            il.Emit(OpCodes.Stloc, value);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldloca, value);
            il.Emit(OpCodes.Ldobj, rawResult);
            il.Emit(OpCodes.Stobj, rawResult);
        }
        il.Emit(OpCodes.Ret);
        return (OriginalCaller)method.CreateDelegate(typeof(OriginalCaller));
    }

    private static ModuleBuilder Module()
    {
        const string name = "Scotland2.Mono.Hooks.Generated";
        return _module ??= AppDomain.CurrentDomain
            .DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run).DefineDynamicModule(name);
    }

    private static Type NativeDelegate(string name, Type result, Type[] args)
    {
        var type = Module().DefineType(name, TypeAttributes.Public | TypeAttributes.Sealed, typeof(MulticastDelegate));
        type.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(UnmanagedFunctionPointerAttribute).GetConstructor([typeof(CallingConvention)])!,
            new object[] { CallingConvention.Cdecl }));
        type.DefineConstructor(
            MethodAttributes.RTSpecialName | MethodAttributes.HideBySig | MethodAttributes.Public,
            CallingConventions.Standard,
            new[] { typeof(object), typeof(IntPtr) }).SetImplementationFlags(MethodImplAttributes.Runtime);
        type.DefineMethod(
            "Invoke",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual,
            result,
            args).SetImplementationFlags(MethodImplAttributes.Runtime);
        return type.CreateType();
    }

    /// <summary>
    /// A type with the same contents that Mono passes to native code as it is. It would convert or copy strings, booleans and
    /// others.
    /// </summary>
    private static Type Raw(Type type)
    {
        if (type == typeof(void))
            return type;
        if (type.IsByRef || type.IsPointer || !type.IsValueType)
            return typeof(IntPtr);
        if (type.IsEnum)
            type = Enum.GetUnderlyingType(type);
        if (type == typeof(bool))
            return typeof(byte);
        if (type == typeof(char))
            return typeof(ushort);
        return IsRaw(type) ? type : Twin(type);
    }

    private static bool IsRaw(Type type)
    {
        if (type.IsPrimitive)
            return type != typeof(bool) && type != typeof(char);
        // DateTime is one without a fixed layout, and is converted.
        if (type.IsGenericType || type.IsAutoLayout)
            return false;
        foreach (var field in Fields(type))
        {
            var inner = field.FieldType;
            if (field.IsDefined(typeof(MarshalAsAttribute), false))
                return false;
            if (!inner.IsPointer && !inner.IsEnum && !(inner.IsValueType && IsRaw(inner)))
                return false;
        }
        return true;
    }

    private static FieldInfo[] Fields(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static Type Twin(Type type)
    {
        if (Twins.TryGetValue(type, out var twin))
            return twin;

        var fields = Fields(type);
        var builder = Module().DefineType(
            "Twin" + Twins.Count,
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
            typeof(ValueType));
        for (var i = 0; i < fields.Length; i++)
        {
            if (fields[i].IsDefined(typeof(System.Runtime.CompilerServices.FixedBufferAttribute), false))
                throw new NotSupportedException(type + " has a fixed size buffer");
            builder.DefineField("f" + i, Raw(fields[i].FieldType), FieldAttributes.Public);
        }
        twin = builder.CreateType();

        var getOffset = fields.Length == 0 ? null
            : fields[0].GetType().GetMethod("GetFieldOffset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        for (var i = 0; i < fields.Length; i++)
        {
            if (getOffset == null || !Equals(getOffset.Invoke(fields[i], null), getOffset.Invoke(twin.GetField("f" + i), null)))
                throw new NotSupportedException("the layout of " + type + " is not known");
        }
        Twins.Add(type, twin);
        return twin;
    }
}
