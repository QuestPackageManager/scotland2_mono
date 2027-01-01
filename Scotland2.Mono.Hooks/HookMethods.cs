using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace Scotland2.Mono.Hooks;

/// <summary>
/// Generates the methods between MonoMod and native code. They need the exact signature of the target, so they cannot be
/// written in C#.
/// </summary>
/// <remarks>
/// MonoMod 22 could generate most of this, with <c>GenerateTrampoline</c> and <c>GenerateNativeProxy</c>. MonoMod 25, which
/// BSIPA has, removed both. Its successor to the first, <c>IDetour.NextTrampoline</c>, is internal. <c>ILHook</c> is no
/// replacement, because it always runs after every <c>Hook</c> and has no original to call.
/// </remarks>
internal sealed class HookMethods
{
    public delegate void OriginalCaller(IntPtr args, IntPtr result);

    private readonly int _id;
    private readonly MethodBase _target;

    /// <summary>The parameters of the target, starting with <c>this</c>.</summary>
    private readonly Type[] _args;

    private readonly Type _result;

    /// <summary>What native code sees instead of those.</summary>
    private readonly Type[] _rawArgs;

    private readonly Type _rawResult;

    /// <summary>The delegate that MonoMod passes the original as.</summary>
    private readonly Type _originalType;

    /// <summary>The delegate for the native function.</summary>
    public readonly Type NativeType;

    public HookMethods(int id, MethodBase target)
    {
        _id = id;
        _target = target;
        _args = target.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
        if (!target.IsStatic)
        {
            var type = target.DeclaringType!;
            _args = [type.IsValueType ? type.MakeByRefType() : type, .. _args];
        }
        _result = target is MethodInfo method ? method.ReturnType : typeof(void);

        _rawArgs = Array.ConvertAll(_args, NativeTypes.Raw);
        _rawResult = NativeTypes.Raw(_result);
        _originalType = Expression.GetDelegateType([.. _args, _result]);
        NativeType = NativeTypes.MakeDelegate("Native" + id, _rawResult, _rawArgs);
    }

    /// <summary>
    /// What MonoMod calls instead of the target:
    /// <code>
    /// Result Replacement(Original original, Args args) =>
    ///     HookBridge.Enter(id, original) is Native native ? native(args) : original(args);
    /// </code>
    /// </summary>
    public DynamicMethod MakeReplacement()
    {
        var method = NewMethod("native_hook_", _result, [_originalType, .. _args]);
        var il = method.GetILGenerator();
        var native = il.DeclareLocal(NativeType);
        var bypass = il.DefineLabel();

        EmitGetDelegate(il, nameof(HookBridge.Enter), native, bypass, passOriginal: true);
        il.Emit(OpCodes.Ldloc, native);
        for (var i = 0; i < _args.Length; i++)
        {
            // Reads the argument as its raw type, which has the same bytes. Argument 0 is the original.
            il.Emit(OpCodes.Ldarga, (short)(i + 1));
            il.Emit(OpCodes.Ldobj, _rawArgs[i]);
        }
        // Not an unmanaged calli to the function pointer. On desktop Mono that took over three times as long (188 ns), and
        // does not work with structs.
        EmitInvoke(il, NativeType);
        // if native result type does not match managed result type, convert it back to managed type. This is the same as the arguments, which are passed by reference.
        if (_rawResult != _result)
        {
            // The same for the result, which needs an address to be read as another type.
            var raw = il.DeclareLocal(_rawResult);
            il.Emit(OpCodes.Stloc, raw);
            il.Emit(OpCodes.Ldloca, raw);
            il.Emit(OpCodes.Ldobj, _result);
        }
        il.Emit(OpCodes.Ret);

        il.MarkLabel(bypass);
        for (var i = 0; i <= _args.Length; i++)
            il.Emit(OpCodes.Ldarg, (short)i);
        EmitInvoke(il, _originalType);
        il.Emit(OpCodes.Ret);
        return method;
    }

    /// <summary>
    /// What native code calls the target with:
    /// <code>
    /// void CallOriginal(void** args, Result* result) =>
    ///     *result = HookBridge.Original(id) is Original original ? original(*args[0], ...) : Target(*args[0], ...);
    /// </code>
    /// </summary>
    public OriginalCaller MakeOriginalCaller()
    {
        var method = NewMethod("native_hook_original_", typeof(void), [typeof(IntPtr), typeof(IntPtr)]);
        var il = method.GetILGenerator();
        var original = il.DeclareLocal(_originalType);
        var direct = il.DefineLabel();
        var done = il.DefineLabel();

        EmitGetDelegate(il, nameof(HookBridge.Original), original, direct, passOriginal: false);
        il.Emit(OpCodes.Ldloc, original);
        EmitReadArgs(il);
        EmitInvoke(il, _originalType);
        il.Emit(OpCodes.Br, done);

        il.MarkLabel(direct);
        EmitReadArgs(il);
        if (_target is ConstructorInfo constructor)
            il.Emit(OpCodes.Call, constructor);
        else
            il.Emit(OpCodes.Call, (MethodInfo)_target);

        il.MarkLabel(done);
        if (_result != typeof(void))
        {
            // *result = value, as the raw type.
            var value = il.DeclareLocal(_result);
            il.Emit(OpCodes.Stloc, value);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldloca, value);
            il.Emit(OpCodes.Ldobj, _rawResult);
            il.Emit(OpCodes.Stobj, _rawResult);
        }
        il.Emit(OpCodes.Ret);
        return (OriginalCaller)method.CreateDelegate(typeof(OriginalCaller));
    }

    private DynamicMethod NewMethod(string prefix, Type result, Type[] args) =>
        // true skips visibility checks, because targets and their types can be private.
        new(prefix + _id, result, args, typeof(HookBridge).Module, true);

    /// <summary>Stores the delegate that a method of <see cref="HookBridge"/> returns, or jumps if that is null.</summary>
    private void EmitGetDelegate(ILGenerator il, string getter, LocalBuilder local, Label ifNull, bool passOriginal)
    {
        il.Emit(OpCodes.Ldc_I4, _id);
        if (passOriginal)
            il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(HookBridge).GetMethod(getter)!);
        il.Emit(OpCodes.Castclass, local.LocalType!);
        il.Emit(OpCodes.Stloc, local);
        il.Emit(OpCodes.Ldloc, local);
        il.Emit(OpCodes.Brfalse, ifNull);
    }

    /// <summary>Loads the arguments that the first argument, a <c>void**</c>, points to.</summary>
    private void EmitReadArgs(ILGenerator il)
    {
        for (var i = 0; i < _args.Length; i++)
        {
            // args[i], the pointer to the argument.
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4, i * IntPtr.Size);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ldind_I);
            // A pointer to a variable cannot be the operand of ldobj.
            if (_args[i].IsByRef)
                il.Emit(OpCodes.Ldind_I);
            else
                il.Emit(OpCodes.Ldobj, _args[i]);
        }
    }

    private static void EmitInvoke(ILGenerator il, Type delegateType) =>
        il.Emit(OpCodes.Callvirt, delegateType.GetMethod("Invoke")!);
}
