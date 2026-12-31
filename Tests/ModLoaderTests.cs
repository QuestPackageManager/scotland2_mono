using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Tests.Support;
using MatchType = Scotland2.Mono.Interop.MatchType;

namespace Scotland2.Mono.Tests;

[TestFixture]
public class ModLoaderTests
{
    private TempDirectory _directory = null!;
    private FakePlatform _platform = null!;
    private TestLog _log = null!;
    private ModLoader _loader = null!;
    private List<string> _calls = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectory();
        _platform = new FakePlatform();
        _log = new TestLog();
        _loader = new ModLoader(_log, _platform, _platform);
        _calls = [];
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    private string Libs => Path.Combine(_directory.Path, "Libs");
    private string Plugins => Path.Combine(_directory.Path, "Plugins");

    private FakeLibrary AddMod(string name, string version = "1.0.0", ulong versionLong = 0, params string[] dependencies) =>
        _platform.Add(Plugins, name, new FakeLibrary { Calls = _calls, Dependencies = dependencies })
            .Setup(name, version, versionLong).Recording(name);

    private NativeMod Mod(string id) => _loader.All.Single(mod => mod.Id == id);

    #region Lifecycle

    [Test]
    public void EachStage_FinishesForAllModsBeforeTheNext()
    {
        AddMod("a");
        AddMod("b");

        _loader.OpenMods(Plugins);
        _loader.LoadAll();
        _loader.LateLoadAll();

        Assert.That(_calls,
            Is.EqualTo(new[] { "a.setup", "b.setup", "a.load", "b.load", "a.late_load", "b.late_load" }));
        Assert.That(_loader.Mods.Select(mod => mod.State), Is.All.EqualTo(ModState.LateLoaded));
    }

    [Test]
    public void EntryPoints_RunOnce()
    {
        AddMod("a");
        _loader.OpenMods(Plugins);

        for (var i = 0; i < 2; i++)
        {
            _loader.Load(Mod("a"));
            _loader.LateLoadAll();
        }

        Assert.That(_calls, Is.EqualTo(new[] { "a.setup", "a.load", "a.late_load" }));
    }

    [Test]
    public void LateLoad_RunsLoadFirst()
    {
        AddMod("a");
        _loader.OpenMods(Plugins);

        _loader.LateLoad(Mod("a"));

        Assert.That(_calls, Is.EqualTo(new[] { "a.setup", "a.load", "a.late_load" }));
    }

    [Test]
    public void Mods_LoadAfterTheirDependencies()
    {
        AddMod("a", dependencies: "z.fake");
        AddMod("z");

        _loader.OpenMods(Plugins);

        Assert.That(_platform.Loaded, Is.EqualTo(new[] { "z.fake", "a.fake" }));
        Assert.That(_loader.DependenciesOf(Mod("a")), Is.EqualTo(new[] { Mod("z") }));
    }

    [Test]
    public void Libraries_AreOpenedButNeverCalled()
    {
        _platform.Add(Libs, "lib", new FakeLibrary { Calls = _calls }).Setup("lib", "1.0.0").Recording("lib");

        _loader.OpenLibraries(Libs);
        _loader.OpenMods(Plugins);
        _loader.LoadAll();
        _loader.LateLoadAll();

        Assert.That(_platform.Loaded, Is.EqualTo(new[] { "lib.fake" }));
        Assert.That(_calls, Is.Empty);
        Assert.That(_loader.Mods, Is.Empty);
    }

#if !GAME_WINDOWS // Where the operating system does not find them in the first place.
    [Test]
    public void EntryPointsOfDependencies_AreNotInherited()
    {
        AddMod("a");
        _platform.Add(Plugins, "b", new FakeLibrary { Dependencies = ["a.fake"] });

        _loader.OpenMods(Plugins);
        _loader.LoadAll();
        _loader.LateLoadAll();

        Assert.That(_calls, Is.EqualTo(new[] { "a.setup", "a.load", "a.late_load" }));
        Assert.That(Mod("b").State, Is.EqualTo(ModState.LateLoaded));
    }
#endif

    [Test]
    public void ModsThatDependOnAFailedMod_Fail()
    {
        AddMod("z").On("load", () => throw new InvalidOperationException("boom"));
        AddMod("m", dependencies: "z.fake");
        AddMod("a", dependencies: "m.fake");
        AddMod("other");

        _loader.OpenMods(Plugins);
        _loader.LoadAll();
        _loader.LateLoadAll();

        Assert.That(_calls.Where(call => !call.EndsWith("setup")), Is.EqualTo(new[] { "other.load", "other.late_load" }));
        Assert.That(Mod("m").Error, Does.Contain("depends on z"));
        Assert.That(Mod("a").Error, Does.Contain("depends on m"));
        Assert.That(_log.Errors, Has.Count.EqualTo(3), "each failure is logged once");
    }

    [Test]
    public void ModThatThrows_LogsTheStackTrace()
    {
        AddMod("a").On("load", () => throw new InvalidOperationException("boom"));

        _loader.OpenMods(Plugins);
        _loader.LoadAll();

        Assert.That(_log.Errors, Has.One.Contains(nameof(ModThatThrows_LogsTheStackTrace)));
    }

    [Test]
    public void ModThatThrows_FailsWithoutStoppingOthers()
    {
        AddMod("a").On("load", () => throw new InvalidOperationException("boom"));
        AddMod("b");

        _loader.OpenMods(Plugins);
        _loader.LoadAll();
        _loader.LateLoadAll();

        Assert.That(Mod("a").State, Is.EqualTo(ModState.Failed));
        Assert.That(Mod("a").Error, Does.Contain("boom"));
        Assert.That(_calls, Does.Not.Contain("a.late_load").And.Contains("b.late_load"));
    }

    [Test]
    public void ModThatCannotOpen_IsRecordedWithItsError()
    {
        _platform.Add(Plugins, "bad", new FakeLibrary { LoadError = "missing import" });
        AddMod("good");

        _loader.OpenMods(Plugins);
        _loader.LoadAll();
        _loader.LateLoadAll();

        Assert.That(Mod("bad").State, Is.EqualTo(ModState.Failed));
        Assert.That(Mod("bad").Error, Is.EqualTo("missing import"));
        Assert.That(Mod("good").State, Is.EqualTo(ModState.LateLoaded));
        Assert.That(_log.Errors, Has.Some.Contains("bad.fake"));
    }

    [Test]
    public void MissingDirectory_IsNotAFailure()
    {
        _loader.OpenLibraries(Libs);
        _loader.OpenMods(Plugins);

        Assert.That(_loader.All, Is.Empty);
        Assert.That(_loader.Failed, Is.False);
        Assert.That(_log.Errors, Is.Empty);
    }

    [Test]
    public void OtherFiles_AreIgnored()
    {
        AddMod("a");
        File.WriteAllText(Path.Combine(Plugins, "readme.txt"), "");

        _loader.OpenMods(Plugins);

        Assert.That(_loader.All, Has.Count.EqualTo(1));
    }

    [Test]
    public void OpeningTheSameFolderTwice_DoesNotReloadMods()
    {
        AddMod("a");

        _loader.OpenMods(Plugins);
        _loader.OpenMods(Plugins);

        Assert.That(_platform.Loaded, Has.Count.EqualTo(1));
        Assert.That(_calls, Is.EqualTo(new[] { "a.setup" }));
    }

    [Test]
    public void Phases_AreReportedWhileTheyRun()
    {
        var states = new List<(LoadPhase, bool, bool)>();
        _loader.StateChanged += () => states.Add((_loader.Phase, _loader.LibsOpened, _loader.ModsOpened));

        _loader.OpenLibraries(Libs);
        _loader.OpenMods(Plugins);

        Assert.That(states, Is.EqualTo(new[]
        {
            (LoadPhase.Libs, false, false), (LoadPhase.Libs, true, false),
            (LoadPhase.Mods, true, false), (LoadPhase.Mods, true, true),
        }));
    }

    #endregion

    #region Setup

    [TestCase("1.2.3", "1.2.3")]
    [TestCase("not a version", "not a version")]
    [TestCase(null, "")]
    public void Version_IsWhatTheModGave(string? text, string expected)
    {
        AddMod("a").Setup("a", text);

        _loader.OpenMods(Plugins);

        Assert.That(Mod("a").VersionText, Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void MissingId_FallsBackToTheFileName(string? id)
    {
        AddMod("a").Setup(id, "1.0.0");

        _loader.OpenMods(Plugins);

        Assert.That(Mod("a").IsLoaded);
    }

    #endregion

    #region Queries

    [TestCase(MatchType.IdOnly, "mod", "", 0ul, true)]
    [TestCase(MatchType.IdOnly, "MOD", "", 0ul, false)]
    [TestCase(MatchType.IdVersion, "mod", "2.3.4", 0ul, true)]
    [TestCase(MatchType.IdVersion, "mod", "1.0.0", 0ul, false)]
    [TestCase(MatchType.IdVersionLong, "mod", "", 9ul, true)]
    [TestCase(MatchType.IdVersionLong, "mod", "", 8ul, false)]
    [TestCase(MatchType.Strict, "mod", "2.3.4", 9ul, true)]
    [TestCase(MatchType.Strict, "mod", "2.3.4", 8ul, false)]
    [TestCase((MatchType)99, "mod", "2.3.4", 9ul, true)]
    [TestCase(MatchType.ObjectName, "mod.fake", "", 0ul, true)]
    [TestCase(MatchType.ObjectName, "od.fake", "", 0ul, false)]
    public void Find_UsesTheMatchType(MatchType matchType, string id, string version, ulong versionLong, bool found)
    {
        AddMod("mod", "2.3.4", 9);
        _loader.OpenMods(Plugins);

        var mod = _loader.Find(new ModQuery(id, version, versionLong), matchType);

        Assert.That(mod, found ? Is.SameAs(Mod("mod")) : Is.Null);
    }

    [Test]
    public void Require_DuringLoad_LoadsTheOtherModFirst()
    {
        AddMod("a").On("load", () =>
        {
            _calls.Add("a.load");
            Assert.That(_loader.Require(new ModQuery("b"), MatchType.IdOnly), Is.EqualTo(LoadResult.Loaded));
            _calls.Add("a.load done");
        });
        AddMod("b");

        _loader.OpenMods(Plugins);
        _loader.LoadAll();

        Assert.That(_calls, Is.EqualTo(new[] { "a.setup", "b.setup", "a.load", "b.load", "a.load done" }));
    }

    [Test]
    public void Require_ModsRequiringEachOther_DoNotLoop()
    {
        AddMod("a").On("load", () => _loader.Require(new ModQuery("b"), MatchType.IdOnly));
        AddMod("b").On("load", () => _loader.Require(new ModQuery("a"), MatchType.IdOnly));

        _loader.OpenMods(Plugins);
        _loader.LoadAll();

        Assert.That(_loader.Mods.Select(mod => mod.State), Is.All.EqualTo(ModState.Loaded));
    }

    [Test]
    public void Require_ReportsMissingAndFailedMods()
    {
        _platform.Add(Plugins, "bad", new FakeLibrary { LoadError = "missing import" });
        _loader.OpenMods(Plugins);

        Assert.That(_loader.Require(new ModQuery("bad"), MatchType.IdOnly), Is.EqualTo(LoadResult.Failed));
        Assert.That(_loader.Require(new ModQuery("other"), MatchType.IdOnly), Is.EqualTo(LoadResult.NotFound));
    }

    #endregion

    #region Unload

    [Test]
    public void Unload_CallsUnloadAndRemovesTheMod()
    {
        AddMod("a");
        _loader.OpenMods(Plugins);
        var mod = Mod("a");

        Assert.That(_loader.Unload(new ModQuery("a"), MatchType.IdOnly));

        Assert.That(_calls, Is.EqualTo(new[] { "a.setup", "a.unload" }));
        Assert.That(_platform.Unloaded, Is.EqualTo(new[] { "a.fake" }));
        Assert.That(_loader.Find(new ModQuery("a"), MatchType.IdOnly), Is.Null);
        Assert.That(() => mod.Handle, Throws.TypeOf<ObjectDisposedException>());

        // The fake platform throws if anything touches the closed handle.
        _loader.LoadAll();
        _loader.LateLoadAll();
        Assert.That(_calls, Has.Count.EqualTo(2));
    }

    [Test]
    public void Unload_UnknownMod_Succeeds() =>
        Assert.That(_loader.Unload(new ModQuery("nothing"), MatchType.IdOnly));

    [Test]
    public void Unload_RefusesWhileAnotherModLinksToIt()
    {
        AddMod("a", dependencies: "z.fake");
        AddMod("z");
        _loader.OpenMods(Plugins);

        Assert.That(_loader.Unload(new ModQuery("z"), MatchType.IdOnly), Is.False);
        Assert.That(_loader.Unload(new ModQuery("a"), MatchType.IdOnly));
        Assert.That(_loader.Unload(new ModQuery("z"), MatchType.IdOnly));
    }

    [Test]
    public void Unload_RefusesWhileTheModIsRunning()
    {
        bool? result = null;
        AddMod("a").On("load", () => result = _loader.Unload(new ModQuery("a"), MatchType.IdOnly));
        _loader.OpenMods(Plugins);

        _loader.LoadAll();

        Assert.That(result, Is.False);
        Assert.That(Mod("a").IsLoaded);
    }

    [Test]
    public void Unload_ReportsWhenThePlatformRefuses()
    {
        _platform.Add(Plugins, "a", new FakeLibrary { RefusesUnload = true });
        _loader.OpenMods(Plugins);

        Assert.That(_loader.Unload(new ModQuery("a"), MatchType.IdOnly), Is.False);
        Assert.That(Mod("a").IsOpen);
    }

    #endregion
}
