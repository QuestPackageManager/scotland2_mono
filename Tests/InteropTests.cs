using System;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Scotland2.Mono.Interop;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Tests.Support;

namespace Scotland2.Mono.Tests;

[TestFixture]
public unsafe class InteropTests
{
    // The same numbers are asserted against scotland2/modloader.h in sl2.c.
    [Test]
    public void Layouts_MatchTheHeader()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sizeof(CModInfo), Is.EqualTo(24));
            Assert.That(sizeof(CModResult), Is.EqualTo(40));
            Assert.That(sizeof(CLoadFailed), Is.EqualTo(16));
            Assert.That(sizeof(CLoadResult), Is.EqualTo(48));
            Assert.That(sizeof(CArray), Is.EqualTo(16));
            Assert.That(sizeof(Sl2Api), Is.EqualTo(152));
            Assert.That((int)Marshal.OffsetOf<CModResult>(nameof(CModResult.Path)), Is.EqualTo(24));
            Assert.That((int)Marshal.OffsetOf<CLoadResult>(nameof(CLoadResult.Failed)), Is.EqualTo(8));
            Assert.That((int)MatchType.ObjectName, Is.EqualTo(4));
            Assert.That((int)LoadPhase.Mods, Is.EqualTo(3));
            Assert.That((int)LoadResult.Loaded, Is.EqualTo(2));
        }
    }

    [TestCase("")]
    [TestCase("plain")]
    [TestCase("Ünïcödé 模组 🎵")]
    public void NativeString_RoundTrips(string value) =>
        Assert.That(NativeString.Read(NativeString.Persist(value)), Is.EqualTo(value));

    [Test]
    public void NativeString_ReadsNullAsNull() => Assert.That(NativeString.Read(IntPtr.Zero), Is.Null);

    [Test]
    public void NativeString_SharesEqualStrings() =>
        Assert.That(NativeString.Persist("shared"), Is.EqualTo(NativeString.Persist(new string("shared".ToCharArray()))));

    [Test]
    public void Api_ReportsLoadedAndFailedMods()
    {
        using var directory = new TempDirectory();
        var platform = new FakePlatform();
        platform.Add(directory.Path, "good").Setup("good", "1.0.0", 7);
        platform.Add(directory.Path, "bad", new FakeLibrary { LoadError = "missing import" });
        var log = new TestLog();
        var loader = new ModLoader(log, platform, platform);
        loader.OpenMods(directory.Path);
        var api = new ModloaderApi(loader, log);

        api.GetAll(out var all);
        CLoadResult[] results = [((CLoadResult*)all.Array)[0], ((CLoadResult*)all.Array)[1]];
        Assert.That((int)all.Size, Is.EqualTo(2));
        var failed = results.Single(result => result.Result == LoadResult.Failed);
        var loaded = results.Single(result => result.Result == LoadResult.Loaded);
        Marshal.FreeHGlobal(all.Array);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(NativeString.Read(failed.Failed.Failure), Is.EqualTo("missing import"));
            Assert.That(NativeString.Read(failed.Failed.Path), Does.EndWith("bad.fake"));
            Assert.That(NativeString.Read(loaded.Loaded.Info.Id), Is.EqualTo("good"));
            Assert.That(loaded.Loaded.Info.VersionLong, Is.EqualTo(7));
        }

        api.GetLoaded(out var onlyLoaded);
        Assert.That((int)onlyLoaded.Size, Is.EqualTo(1));
        api.FreeResults(ref onlyLoaded);
        Assert.That(onlyLoaded.Array, Is.EqualTo(IntPtr.Zero));
        Assert.That((int)onlyLoaded.Size, Is.Zero);
        api.FreeResults(ref onlyLoaded); // Freeing twice through the same struct is harmless.
    }

    [Test]
    public void Api_WithNoMods_ReturnsEmptyArrays()
    {
        var platform = new FakePlatform();
        var api = new ModloaderApi(new ModLoader(new TestLog(), platform, platform), new TestLog());

        api.GetLoaded(out var loaded);
        api.GetAll(out var all);

        Assert.That(loaded, Is.EqualTo(default(CArray)));
        Assert.That(all, Is.EqualTo(default(CArray)));
        Assert.That(api.GetFailed(), Is.Zero);
    }

    [Test]
    public void Api_TurnsNullStringsAndPathsIntoFailures()
    {
        var platform = new FakePlatform();
        var api = new ModloaderApi(new ModLoader(new TestLog(), platform, platform), new TestLog());
        var query = default(CModInfo);

        api.GetMod(ref query, (int)MatchType.IdOnly, out var result);

        Assert.That(result.Handle, Is.EqualTo(IntPtr.Zero));
        Assert.That(api.RequireMod(ref query, 0), Is.EqualTo((int)LoadResult.NotFound));
        Assert.That(api.ForceUnload(ref query, 0), Is.EqualTo(1), "a mod that does not exist counts as unloaded");
        Assert.That(api.AddLibraryPath(IntPtr.Zero), Is.Zero);
        Assert.That(api.AddLibraryPath(NativeString.Persist("")), Is.Zero);
    }
}
