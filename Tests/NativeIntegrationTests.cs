using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Platform;
using Scotland2.Mono.Tests.Support;
using MatchType = Scotland2.Mono.Interop.MatchType;

namespace Scotland2.Mono.Tests;

/// <summary>Loads real libraries, through each implementation of <see cref="INativePlatform"/>.</summary>
[TestFixtureSource(nameof(Platforms))]
public class NativeIntegrationTests(string platformName)
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IntFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IntFunctionOfInt(int value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr PointerFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IntFunctionOfString([MarshalAs(UnmanagedType.LPStr)] string value);

    private TempDirectory _directory = null!;
    private INativePlatform _platform = null!;
    private ModLoader _loader = null!;
    private TestLog _log = null!;
    private Sl2Binding? _binding;

    public static IEnumerable<string> Platforms()
    {
#if NET
        yield return nameof(NativeLibraryPlatform);
#endif
#if !NET || DEBUG
        yield return nameof(PInvokePlatform);
#endif
    }

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectory();
        _log = new TestLog();
#if NET && DEBUG
        _platform = platformName == nameof(NativeLibraryPlatform) ? new NativeLibraryPlatform() : new PInvokePlatform();
#elif NET
        Assert.That(platformName, Is.EqualTo(nameof(NativeLibraryPlatform)));
        _platform = new NativeLibraryPlatform();
#else
        Assert.That(platformName, Is.EqualTo(nameof(PInvokePlatform)));
        _platform = new PInvokePlatform();
#endif
        _loader = new ModLoader(_log, _platform);
    }

    [TearDown]
    public void TearDown()
    {
        // Later tests load copies with the same names, which would resolve to these if they stayed open.
        foreach (var mod in _loader.All.Reverse())
            Assert.That(!mod.IsOpen || mod.Unload());

        _binding?.Dispose();
        _directory.Dispose();
    }

    private void OpenMods(params string[] names)
    {
        NativeFixtures.CopyTo(_directory.Path, names);
        _loader.OpenMods(_directory.Path);
    }

    private void Bind(ModloaderEnvironment? environment = null) => _binding = Sl2Binding.Bind(_platform,
        NativeFixtures.PathOf(NativeFixtures.Sl2), _loader, environment ?? new ModloaderEnvironment(), _log);

    private NativeMod Mod(string id) => _loader.All.Single(mod => mod.Id == id);

    private T Function<T>(string modId, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Mod(modId).GetSymbol(name));

    private int Call(string modId, string name) => Function<IntFunction>(modId, name)();
    private int Call(string modId, string name, string argument) => Function<IntFunctionOfString>(modId, name)(argument);

    /// <summary>The original loader aborted the process here, by freeing the mod's string literals.</summary>
    [Test]
    public void Setup_WithStringLiterals_ReadsThemWithoutFreeing()
    {
        OpenMods("basic");

        Assert.That(Mod("basic-mod").VersionText, Is.EqualTo("1.2.3"));
        Assert.That(Mod("basic-mod").VersionLong, Is.EqualTo(42));
    }

    [Test]
    public void EntryPoints_AreEachCalledOnce()
    {
        OpenMods("basic");
        _loader.LoadAll();
        _loader.LateLoadAll();
        _loader.LateLoadAll();

        var calls = Function<IntFunctionOfInt>("basic-mod", "fixture_calls");
        Assert.That(new[] { calls(0), calls(1), calls(2), calls(3) }, Is.EqualTo(new[] { 1, 1, 1, 0 }));
    }

    [Test]
    public void NullSetupStrings_AreHandled()
    {
        OpenMods("null_info");
        Assert.That(Mod("null_info").VersionText, Is.Empty);
    }

    [Test]
    public void ModWithoutEntryPoints_Loads()
    {
        OpenMods("no_entry_points");
        _loader.LoadAll();
        _loader.LateLoadAll();
        Assert.That(Mod("no_entry_points").State, Is.EqualTo(ModState.LateLoaded));
    }

    [Test]
    public void DependentMod_LoadsAfterItsDependency()
    {
        OpenMods("a_dependent", "z_dependency");
        _loader.LoadAll();

        Assert.That(_loader.All.Select(mod => mod.Id), Is.EqualTo(new[] { "dependency", "dependent" }));
        Assert.That(Call("dependent", "fixture_value"), Is.EqualTo(99), "load of the dependency must run first");
    }

    [Test]
    public void EntryPointsOfALinkedMod_RunOnce()
    {
        OpenMods("basic", "inherits_entry_points");
        _loader.LateLoadAll();

        Assert.That(Call("inherits_entry_points", "fixture_dependency_setups"), Is.EqualTo(1));
    }

    [Test]
    public void FileThatIsNotALibrary_FailsWithAMessage()
    {
        File.WriteAllText(Path.Combine(_directory.Path, "broken" + NativeFixtures.Extension), "not a library");

        _loader.OpenMods(_directory.Path);

        Assert.That(Mod("broken").State, Is.EqualTo(ModState.Failed));
        Assert.That(Mod("broken").Error, Is.Not.Empty);
    }

    [Test]
    public void SearchDirectory_IsOnlyAcceptedOnWindows() =>
        Assert.That(_loader.AddSearchDirectory(_directory.Path), Is.EqualTo(NativeFixtures.Extension == ".dll"));

    [Test]
    public void Api_ExposesStateToMods()
    {
        Bind(new ModloaderEnvironment { FilesDir = "/games/Bäat/Native", UnityHandle = (IntPtr)0x1234 });
        _loader.OpenLibraries(Path.Combine(_directory.Path, "missing"));
        OpenMods("api_user");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Call("api-user", "fixture_phase_in_setup"), Is.EqualTo((int)LoadPhase.Mods));
            Assert.That(Call("api-user", "fixture_libs_opened") & 0xFF, Is.EqualTo(1));
            Assert.That(Call("api-user", "fixture_late_mods_opened") & 0xFF, Is.EqualTo(1));
            Assert.That(Call("api-user", "fixture_get_failed") & 0xFF, Is.Zero);
            Assert.That(Call("api-user", "fixture_files_dir_is_stable"), Is.EqualTo(1));
            Assert.That(NativeString.Read(Function<PointerFunction>("api-user", "fixture_files_dir")()),
                Is.EqualTo("/games/Bäat/Native"));
            Assert.That(Function<PointerFunction>("api-user", "fixture_unity_handle")(), Is.EqualTo((IntPtr)0x1234));
        }
    }

    [Test]
    public void Api_LetsModsFindEachOther()
    {
        Bind();
        File.WriteAllText(Path.Combine(_directory.Path, "broken" + NativeFixtures.Extension), "not a library");
        OpenMods("api_user", "basic");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Call("api-user", "fixture_find", "basic-mod"), Is.EqualTo(42));
            Assert.That(Call("api-user", "fixture_find", "missing"), Is.EqualTo(-1));
            Assert.That(Call("api-user", "fixture_count_loaded"), Is.EqualTo(2));
            Assert.That(Call("api-user", "fixture_count_failed"), Is.EqualTo(1));
            Assert.That(Call("api-user", "fixture_require", "basic-mod"), Is.EqualTo((int)LoadResult.Loaded));
            Assert.That(Call("api-user", "fixture_require", "missing"), Is.EqualTo((int)LoadResult.NotFound));
        }
    }

    [Test]
    public void Api_LetsModsUnloadEachOther()
    {
        Bind();
        OpenMods("api_user", "basic");

        Assert.That(Call("api-user", "fixture_unload", "basic-mod") & 0xFF, Is.EqualTo(1));

        Assert.That(_loader.Find(new ModQuery("basic-mod"), MatchType.IdOnly), Is.Null);
        Assert.That(Call("api-user", "fixture_count_loaded"), Is.EqualTo(1));
    }

    [Test]
    public void Api_AfterUnbinding_IsInert()
    {
        Bind();
        OpenMods("api_user");
        _binding!.Dispose();
        _binding = null;

        Assert.That(Call("api-user", "fixture_count_loaded"), Is.Zero);
        Assert.That(Call("api-user", "fixture_get_failed") & 0xFF, Is.EqualTo(1));
    }

    [Test]
    public void Api_CallbacksSurviveGarbageCollection()
    {
        var loader = BindAndForget(out var countLoaded);

        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.That(loader.TryGetTarget(out var alive), "sl2 still calls into it");
        _loader = alive!; // So TearDown unloads its mods.
        Assert.That(countLoaded(), Is.EqualTo(1));
    }

    /// <summary>Leaves sl2 as the only user of the binding. Not inlined, because locals would keep it alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference<ModLoader> BindAndForget(out IntFunction countLoaded)
    {
        Bind();
        OpenMods("api_user");
        countLoaded = Function<IntFunction>("api-user", "fixture_count_loaded");

        var loader = new WeakReference<ModLoader>(_loader);
        _binding = null;
        _loader = new ModLoader(_log, _platform);
        return loader;
    }

    [Test]
    public void Host_WithoutSl2_StillLoadsMods()
    {
        NativeFixtures.CopyTo(Path.Combine(_directory.Path, "Native", "Scotland2", "Plugins"), "basic");

        var host = new ModloaderHost(_log, _directory.Path, _directory.Path, "test", _platform);
        _loader = host.Loader; // So TearDown unloads it.
        host.OpenLibraries();
        host.OpenMods();

        Assert.That(Mod("basic-mod").IsLoaded);
        Assert.That(_log.Errors, Has.One.Contains("C API is unavailable"));
    }
}
