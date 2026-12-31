using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Scotland2.BepInEx.Common;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Tests.Support;

namespace Scotland2.Mono.Tests.BepInEx;

[TestFixture]
public class BridgeDefinitionTests
{
    private TempDirectory _directory = null!;
    private FakePlatform _platform = null!;

    private TestLog _log = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectory();
        _platform = new FakePlatform();
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    private IReadOnlyList<BridgeDefinition> CreateAll()
    {
        _log = new TestLog();
        var loader = new ModLoader(_log, _platform, _platform);
        loader.OpenMods(_directory.Path);
        return BridgeDefinition.CreateAll(loader, _log);
    }

    [TestCase("simple", "scotland2.native.simple")]
    [TestCase("My Mod! 模组", "scotland2.native.My_Mod____")]
    [TestCase("a.b_c-d", "scotland2.native.a.b_c-d")]
    public void Guid_OnlyHasCharactersBepInExAccepts(string id, string guid)
    {
        _platform.Add(_directory.Path, "mod").Setup(id, "1.0.0");

        var bridge = CreateAll().Single();

        Assert.That(bridge.Guid, Is.EqualTo(guid));
        Assert.That(bridge.Name, Is.EqualTo(id));
    }

    [Test]
    public void CollidingIds_GetDifferentGuidsAndTypes()
    {
        _platform.Add(_directory.Path, "1").Setup("a mod", "1.0.0");
        _platform.Add(_directory.Path, "2").Setup("a_mod", "1.0.0");
        _platform.Add(_directory.Path, "3").Setup("A_MOD", "1.0.0");
        _platform.Add(_directory.Path, "4").Setup("a_mod-2", "1.0.0");

        var bridges = CreateAll();

        Assert.That(bridges.Select(bridge => bridge.Guid.ToLowerInvariant()), Is.Unique);
        Assert.That(bridges.Select(bridge => bridge.TypeName.ToLowerInvariant()), Is.Unique);
    }

    [TestCase("1.2.3", "1.2.3")]
    [TestCase("v1.2", "1.2.0")]
    [TestCase("1.2.3-beta.1", "1.2.3-beta.1")]
    [TestCase("nonsense", "0.0.0")]
    [TestCase("", "0.0.0")]
    [TestCase("99999999999999.0.0", "0.0.0")]
    public void Version_IsAlwaysOneBepInExAccepts(string version, string expected)
    {
        _platform.Add(_directory.Path, "mod").Setup("mod", version);
        Assert.That(CreateAll().Single().Version, Is.EqualTo(expected));
        Assert.That(_log.Warnings, Has.Count.EqualTo(expected == NativeMod.DefaultVersion ? 1 : 0));
    }

    [Test]
    public void Dependencies_AreTheBridgesOfLinkedMods()
    {
        _platform.Add(_directory.Path, "a", new FakeLibrary { Dependencies = ["z.fake", "KERNEL32.dll"] })
            .Setup("a", "1.0.0");
        _platform.Add(_directory.Path, "z").Setup("z", "1.0.0");

        var bridges = CreateAll();

        Assert.That(bridges.Single(bridge => bridge.Name == "a").Dependencies, Is.EqualTo(new[] { "scotland2.native.z" }));
        Assert.That(bridges.Single(bridge => bridge.Name == "z").Dependencies, Is.Empty);
    }

    [Test]
    public void FailedMods_GetNoBridge()
    {
        _platform.Add(_directory.Path, "bad", new FakeLibrary { LoadError = "missing import" });
        Assert.That(CreateAll(), Is.Empty);
    }

    [Test]
    public void HostVersion_MatchesTheBuild()
    {
        var built = typeof(HostPlugin).Assembly.GetName().Version!.ToString(3);
        Assert.That(HostPlugin.Version, Is.EqualTo(built), "update HostPlugin.Version with Directory.Build.props");
    }
}
