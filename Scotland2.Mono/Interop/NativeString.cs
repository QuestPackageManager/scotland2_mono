using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Scotland2.Mono.Interop;

/// <summary>Converts between managed strings and UTF-8 <c>char const*</c>.</summary>
internal static unsafe class NativeString
{
    private static readonly Dictionary<string, IntPtr> Pool = new(StringComparer.Ordinal);

    /// <summary>Copies a native string. Never takes ownership of <paramref name="pointer"/>.</summary>
    public static string? Read(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
            return null;

        var bytes = (byte*)pointer;
        var length = 0;
        while (bytes[length] != 0)
            length++;

        return length == 0 ? string.Empty : Encoding.UTF8.GetString(bytes, length);
    }

    /// <summary>
    /// Returns a native copy that stays valid until the process exits. Equal strings share one copy.
    /// </summary>
    /// <remarks>
    /// Mods keep pointers they get from the C API, and upstream's API gives them no way to free most of them. The pool makes
    /// that safe, and stays small because it only holds ids, versions, paths and error messages.
    /// </remarks>
    public static IntPtr Persist(string value)
    {
        lock (Pool)
        {
            if (Pool.TryGetValue(value, out var existing))
                return existing;

            var bytes = Encoding.UTF8.GetBytes(value);
            var pointer = Marshal.AllocHGlobal(bytes.Length + 1);
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            Marshal.WriteByte(pointer, bytes.Length, 0);
            Pool.Add(value, pointer);
            return pointer;
        }
    }
}
