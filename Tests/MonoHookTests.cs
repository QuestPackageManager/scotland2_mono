using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Platform;
using Scotland2.Mono.Tests.Support;
#if !NET
using HarmonyLib;
#endif

namespace Scotland2.Mono.Tests;

/// <summary>Hooks C# methods from a real native mod, mono_hooks.c.</summary>
[TestFixture]
public unsafe class MonoHookTests
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InstallFunction(IntPtr method, int hook, out IntPtr error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int UninstallFunction(int hook);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AddFunction(int a, int b);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr PointerFunction();

    private struct Vector3(float x, float y, float z)
    {
        public float X = x, Y = y, Z = z;
    }

    private class Targets(float scale)
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Add(int a, int b) => a + b;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Vector3 Move(Vector3 by, float factor) => new(by.X * factor + scale, by.Y * factor, by.Z * factor);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Describe(string value, bool flag, char letter) =>
            value is null ? throw new ArgumentNullException(nameof(value)) : value + flag + letter;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Increment(int a) => a + 1;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static T Generic<T>(T value) => value;
    }

    private const int Add = 0, Move = 1, Describe = 2, Twice = 3;

    private TempDirectory _directory = null!;
    private ModLoader _loader = null!;
    private Sl2Binding _binding = null!;

    private static bool OnMono => Type.GetType("Mono.Runtime") is not null;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectory();
        var platform = NativePlatform.Create();
        var log = new TestLog();
        _loader = new ModLoader(log, platform);
        _binding = Sl2Binding.Bind(platform, NativeFixtures.PathOf(NativeFixtures.Sl2), _loader, new ModloaderEnvironment(), log);
        NativeFixtures.CopyTo(_directory.Path, "mono_hooks");
        _loader.OpenMods(_directory.Path);
    }

    [TearDown]
    public void TearDown()
    {
        if (OnMono)
            foreach (var hook in new[] { Add, Move, Describe, Twice })
                Function<UninstallFunction>("fixture_uninstall")(hook);
        Assert.That(_loader.All.Single().Unload());
        _binding.Dispose();
        _directory.Dispose();
    }

    private T Function<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(_loader.All.Single().GetSymbol(name));

    private (MonoHookResult Result, string? Error) Install(MethodBase method, int hook)
    {
#pragma warning disable CS8500 // What mono_method_get_object returns.
        var result = Function<InstallFunction>("fixture_install")(*(IntPtr*)&method, hook, out var error);
#pragma warning restore CS8500
        return ((MonoHookResult)result, NativeString.Read(error));
    }

    private static MethodInfo Target(string name) => typeof(Targets).GetMethod(name)!;

    [Test]
    public void OtherRuntimes_ReportThatHooksAreUnavailable()
    {
        if (OnMono)
            Assert.Ignore("This is Mono.");
        var (result, error) = Install(Target(nameof(Targets.Add)), Add);
        Assert.That(result, Is.EqualTo(MonoHookResult.Unavailable));
        Assert.That(error, Does.Contain("Mono"));
    }

#if !NET
    private void InstallOnMono(string target, int hook)
    {
        if (!OnMono)
            Assert.Ignore("Needs Mono.");
        Assert.That(Install(Target(target), hook), Is.EqualTo((MonoHookResult.Installed, (string?)null)));
    }

    [Test]
    public void Hook_RunsUntilItIsUninstalled()
    {
        InstallOnMono(nameof(Targets.Add), Add);
        // Before the hook first ran, when MonoMod has not handed out the original yet.
        Assert.That(Function<AddFunction>("fixture_add_original")(1, 2), Is.EqualTo(3));
        Assert.That(Targets.Add(1, 2), Is.EqualTo(1003));
        Assert.That(Function<AddFunction>("fixture_add_original")(1, 2), Is.EqualTo(3));

        var uninstall = Function<UninstallFunction>("fixture_uninstall");
        Assert.That(uninstall(Add), Is.EqualTo(1));
        Assert.That(uninstall(Add), Is.Zero, "it is not installed anymore");
        Assert.That(Targets.Add(1, 2), Is.EqualTo(3));
        Assert.That(Function<AddFunction>("fixture_add_original")(1, 2), Is.EqualTo(3));

        InstallOnMono(nameof(Targets.Add), Add);
        Assert.That(Targets.Add(1, 2), Is.EqualTo(1003));
    }

    [Test]
    public void Structs_ArePassedAsInC()
    {
        InstallOnMono(nameof(Targets.Move), Move);
        Assert.That(new Targets(0.5f).Move(new Vector3(1, 2, 3), 2), Is.EqualTo(new Vector3(102.5f, 4, 6)));
    }

    [Test]
    public void ExceptionsOfTheOriginal_AreReturned()
    {
        InstallOnMono(nameof(Targets.Describe), Describe);
        Assert.That(Targets.Describe("a", true, 'b'), Is.EqualTo("aTrueb"));
        for (var i = 0; i < 1000; i++)
            Assert.That(Targets.Describe(null!, true, 'b'), Is.Null);

        var describeNull = Function<PointerFunction>("fixture_describe_null");
        var takeException = Function<PointerFunction>("fixture_take_exception");
        Assert.That(describeNull(), Is.EqualTo(IntPtr.Zero));
        var address = takeException();
#pragma warning disable CS8500
        Assert.That(*(object*)&address, Is.TypeOf<ArgumentNullException>());
#pragma warning restore CS8500
        Assert.That(takeException(), Is.EqualTo(IntPtr.Zero), "it was already taken");
    }

    [Test]
    public void ExceptionsNobodyTook_AreForgottenByTheNextOriginal()
    {
        InstallOnMono(nameof(Targets.Describe), Describe);
        InstallOnMono(nameof(Targets.Add), Add);
        Function<PointerFunction>("fixture_describe_null")();
        Assert.That(Function<AddFunction>("fixture_add_original")(1, 2), Is.EqualTo(3));
        Assert.That(Function<PointerFunction>("fixture_take_exception")(), Is.EqualTo(IntPtr.Zero));
    }

    // TODO: Test that of two native hooks on the same method, the last one installed runs first.

    private static void TimesTen(ref int a) => a *= 10;

    [Test]
    public void Harmony_CanPatchTheSameMethod()
    {
        InstallOnMono(nameof(Targets.Increment), Twice);
        var harmony = new Harmony("scotland2.tests");
        harmony.Patch(Target(nameof(Targets.Increment)),
            new HarmonyMethod(typeof(MonoHookTests).GetMethod(nameof(TimesTen), BindingFlags.Static | BindingFlags.NonPublic)));
        try
        {
            Assert.That(Targets.Increment(1), Is.EqualTo(22));
        }
        finally
        {
            harmony.UnpatchSelf();
        }
    }

    [Test]
    public void MethodsWithoutTheirOwnCode_AreUnsupported()
    {
        if (!OnMono)
            Assert.Ignore("Needs Mono.");
        var generic = Target(nameof(Targets.Generic));
        foreach (var method in new[]
                 {
                     generic, generic.MakeGenericMethod(typeof(string)), typeof(System.IO.Stream).GetMethod("Flush")!,
                 })
        {
            var (result, error) = Install(method, Add);
            Assert.That(result, Is.EqualTo(MonoHookResult.Unsupported), error);
            Assert.That(error, Is.Not.Empty);
        }
    }
#endif
}
