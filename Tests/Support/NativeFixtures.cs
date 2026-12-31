using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Scotland2.Mono.Tests.Support;

/// <summary>The libraries built from Scotland2_Native.</summary>
internal static class NativeFixtures
{
    private static readonly string BuildDirectory = typeof(NativeFixtures).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeBuildDir").Value!;

    public static string Extension { get; } =
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".dll" :
        RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? ".dylib" : ".so";

    public static string Sl2 { get; } = Extension == ".dll" ? "sl2.dll" : "libsl2" + Extension;

    public static string PathOf(string name)
    {
        var path = name == Sl2
            ? Path.Combine(BuildDirectory, name)
            : Path.Combine(BuildDirectory, "test_mods", name + Extension);

        // Not skipped: a missing build must not look like a passing run.
        Assert.That(path, Does.Exist,
            "Build the fixtures first, in Scotland2_Native: qpm2 restore && meson setup build && meson compile -C build");
        return path;
    }

    public static void CopyTo(string directory, params string[] names)
    {
        Directory.CreateDirectory(directory);
        foreach (var name in names)
            File.Copy(PathOf(name), Path.Combine(directory, Path.GetFileName(PathOf(name))));
    }
}
