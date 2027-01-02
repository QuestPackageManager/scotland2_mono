using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Scotland2.Mono.Hooks;

/// <summary>Makes the types that C# code needs to call native functions. Not thread safe.</summary>
internal static class NativeTypes
{
    private static readonly Dictionary<Type, Type> Twins = new();
    private static ModuleBuilder? _module;

    private static ModuleBuilder Module()
    {
        const string name = "Scotland2.Mono.Hooks.Generated";
        return _module ??= AppDomain.CurrentDomain
            .DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run).DefineDynamicModule(name);
    }

    /// <summary>A delegate for a C function. Generic ones, such as Func, cannot be made from a function pointer.</summary>
    public static Type MakeDelegate(string name, Type result, Type[] args)
    {
        var type = Module().DefineType(name, TypeAttributes.Public | TypeAttributes.Sealed, typeof(MulticastDelegate));
        type.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(UnmanagedFunctionPointerAttribute).GetConstructor([typeof(CallingConvention)])!,
            new object[] { CallingConvention.Cdecl }));
        // The runtime implements both methods of a delegate, so they have no code.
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
    public static Type Raw(Type type)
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
            if (fields[i].IsDefined(typeof(FixedBufferAttribute), false))
                throw new NotSupportedException(type + " has a fixed size buffer");
            builder.DefineField("f" + i, Raw(fields[i].FieldType), FieldAttributes.Public);
        }
        twin = builder.CreateType();

        // Checks that the copy has the same layout. Only Mono has this method, and it is private.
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
