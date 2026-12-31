using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.Mono;
using Mono.Cecil;
using NUnit.Framework;
using Scotland2.BepInEx.Common;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Tests.Support;

namespace Scotland2.Mono.Tests.BepInEx;

/// <summary>
/// Runs generated plugins through BepInEx's own chainloader. Only the part that needs Unity is replaced: adding a component
/// on Mono, and hooking the game's runtime on IL2CPP.
/// </summary>
[TestFixture]
public class ChainloaderTests
{
    /// <summary>Uses BepInEx's code for scanning, validating, ordering and registering plugins.</summary>
    private sealed class TestChainloader<TPlugin>(Func<Type, TPlugin?> create) : BaseChainloader<TPlugin>
        where TPlugin : class
    {
        public List<Type> Started { get; } = [];

        public override TPlugin LoadPlugin(PluginInfo pluginInfo, Assembly pluginAssembly)
        {
            var type = pluginAssembly.GetType(pluginInfo.TypeName, true)!;
            Started.Add(type);
            return create(type)!;
        }
    }

    private static TempDirectory _game = null!;
    private static string _workingDirectory = null!;

    private TempDirectory _directory = null!;
    private FakePlatform _platform = null!;
    private TestLog _log = null!;
    private List<string> _calls = null!;
    private ModloaderHost _host = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        // BepInEx derives all its folders from the game's executable, once per process.
        _game = new TempDirectory();
#if GAME_MACOS
        Paths.SetExecutablePath(Path.Combine(_game.Path, "Game.app", "Contents", "MacOS", "Game"));
#else
        Paths.SetExecutablePath(Path.Combine(_game.Path, "Game.exe"));
#endif
        Directory.CreateDirectory(Paths.PluginPath);

        // It resolves the base classes of plugins by scanning these folders.
        TypeLoader.SearchDirectories.Add(TestContext.CurrentContext.TestDirectory);

        // In a game, BepInEx's assemblies are neither in the working directory nor known to the .NET host. Cecil looks in
        // both by itself, which would hide that something is not resolved through BepInEx.
        _workingDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_game.Path);
        const string hostAssemblies = "TRUSTED_PLATFORM_ASSEMBLIES";
        var assemblies = ((string)AppContext.GetData(hostAssemblies)!).Split(Path.PathSeparator)
            .Where(path => !Path.GetFileName(path).StartsWith("BepInEx.", StringComparison.Ordinal));
        AppContext.SetData(hostAssemblies, string.Join(Path.PathSeparator, assemblies));
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        Directory.SetCurrentDirectory(_workingDirectory);
        _game.Dispose();
    }

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectory();
        _platform = new FakePlatform();
        _log = new TestLog();
        _calls = [];
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    private string Cache => Path.Combine(_directory.Path, "cache");

    private FakeLibrary AddMod(string file, string id, params string[] dependencies) => _platform
        .Add(Path.Combine(_directory.Path, "Native", "Scotland2", "Plugins"), file,
            new FakeLibrary { Calls = _calls, Dependencies = dependencies })
        .Setup(id, "1.2.3").Recording(id);

    private void Bootstrap(Type baseType, Action<string> loadPlugins)
    {
        _host = new ModloaderHost(_log, _directory.Path, _directory.Path, "test", _platform, _platform);
        NativeModBootstrap.Start(_host, _log, baseType, Cache, loadPlugins);
    }

    /// <summary>The host plugin is running when it starts the others, so BepInEx already knows it.</summary>
    private static void RegisterHost<TPlugin>(BaseChainloader<TPlugin> chainloader, Type host)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(host.Assembly.Location,
            TypeLoader.ReaderParameters);
        chainloader.Plugins[HostPlugin.Guid] =
            BaseChainloader<TPlugin>.ToPluginInfo(assembly.MainModule.GetType(host.FullName), host.Assembly.Location)
            ?? throw new InvalidOperationException("BepInEx does not accept the host plugin");
    }

    private static TestChainloader<BasePlugin> Il2CppChainloader()
    {
        var chainloader = new TestChainloader<BasePlugin>(type =>
        {
            var plugin = (BasePlugin)Activator.CreateInstance(type)!;
            plugin.Load();
            return plugin;
        });
        RegisterHost(chainloader, typeof(Scotland2.BepInEx.IL2CPP.Plugin));
        return chainloader;
    }

    [Test]
    public void IL2CPP_EveryModBecomesARunningPlugin()
    {
        AddMod("a", "Mod A", "z.fake");
        AddMod("z", "Mod Z");
        var chainloader = Il2CppChainloader();

        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), path => chainloader.LoadPlugins(path));

        Assert.That(chainloader.DependencyErrors, Is.Empty);
        Assert.That(_log.Errors, Has.None.Contains("failed"));

        var info = chainloader.Plugins["scotland2.native.Mod_A"];
        var plugin = (Scotland2.BepInEx.IL2CPP.NativeModPlugin)info.Instance;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(info.Metadata.Name, Is.EqualTo("Mod A"));
            Assert.That(info.Metadata.Version.ToString(), Is.EqualTo("1.2.3"));
            Assert.That(info.Dependencies.Select(dependency => dependency.DependencyGUID),
                Is.EquivalentTo(new[] { "scotland2", "scotland2.native.Mod_Z" }));
            Assert.That(plugin.Mod.Id, Is.EqualTo("Mod A"));
            Assert.That(plugin.Log.SourceName, Is.EqualTo("Mod A"));
            Assert.That(plugin.Config.ConfigFilePath, Does.EndWith("scotland2.native.Mod_A.cfg"));
        }

        _host.Loader.LateLoadAll(); // What Plugin does when the chainloader finishes.
        Assert.That(_calls, Is.EqualTo(new[]
        {
            "Mod Z.setup", "Mod A.setup", "Mod Z.load", "Mod A.load", "Mod Z.late_load", "Mod A.late_load",
        }));
    }

    [Test]
    public void Mono_BepInExAcceptsEveryPlugin()
    {
        AddMod("a", "Mod A", "z.fake");
        AddMod("z", "Mod Z");
        // MonoBehaviour cannot be constructed outside Unity.
        var chainloader = new TestChainloader<BaseUnityPlugin>(_ => null);
        RegisterHost(chainloader, typeof(Scotland2.BepInEx.Mono.Plugin));

        Bootstrap(typeof(Scotland2.BepInEx.Mono.NativeModPlugin), path => chainloader.LoadPlugins(path));

        Assert.That(chainloader.DependencyErrors, Is.Empty);
        Assert.That(chainloader.Started.Select(type => type.GetCustomAttribute<BepInPlugin>()!.GUID),
            Is.EqualTo(new[] { "scotland2.native.Mod_Z", "scotland2.native.Mod_A" }));
        Assert.That(chainloader.Started,
            Has.All.Matches<Type>(type => type.IsSubclassOf(typeof(Scotland2.BepInEx.Mono.NativeModPlugin))));
    }

    [Test]
    public void IL2CPP_ModsWhosePluginIsRejected_DoNotRun()
    {
        AddMod("a", "a");
        AddMod("b", "b");
        var chainloader = Il2CppChainloader();
        // BepInEx rejects plugins whose dependencies are missing, here the host.
        chainloader.Plugins.Remove(HostPlugin.Guid);

        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), path => chainloader.LoadPlugins(path));
        _host.Loader.LateLoadAll();

        Assert.That(chainloader.DependencyErrors, Has.Count.EqualTo(2));
        Assert.That(_calls, Is.EqualTo(new[] { "a.setup", "b.setup" }));
    }

    [Test]
    public void FailureToStartPlugins_IsNotHidden()
    {
        AddMod("a", "a");
        Assert.That(() => Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin),
            _ => throw new InvalidOperationException("chainloader broke")),
            Throws.InvalidOperationException.With.Message.EqualTo("chainloader broke"));
    }

    [Test]
    public void NoMods_StartNoPlugins()
    {
        var called = false;
        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), _ => called = true);
        Assert.That(called, Is.False);
    }

    [Test]
    public void GeneratedAssembly_IsReusedUntilTheModsChange()
    {
        var directories = new List<string>();
        AddMod("a", "a");

        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), directories.Add);
        var marker = Path.Combine(directories[0], "marker");
        File.WriteAllText(marker, "");
        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), directories.Add);
        Assert.That(marker, Does.Exist, "the folder was reused, not rewritten");
        AddMod("b", "b");
        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), directories.Add);

        Assert.That(directories[1], Is.EqualTo(directories[0]));
        Assert.That(directories[2], Is.Not.EqualTo(directories[0]));
        Assert.That(Directory.GetDirectories(Cache), Is.EqualTo(new[] { directories[2] }), "old ones are deleted");
    }

    [Test]
    public void IL2CPP_FailedModsAreNotReportedAsRunning()
    {
        AddMod("z", "z").On("load", () => throw new InvalidOperationException("boom"));
        AddMod("a", "a", "z.fake");
        AddMod("other", "other");
        var chainloader = Il2CppChainloader();

        Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), path => chainloader.LoadPlugins(path));

        Assert.That(chainloader.Plugins.Keys, Is.EquivalentTo(new[] { HostPlugin.Guid, "scotland2.native.other" }));
        Assert.That(_calls, Has.Member("other.load").And.No.Member("a.load"));
        Assert.That(_log.Errors, Has.One.Contains("boom"));
        Assert.That(chainloader.DependencyErrors, Has.One.Contains("Skipping [a 1.2.3]"));
    }

    [Test]
    public void OldAssemblyThatCannotBeDeleted_IsReported()
    {
        AddMod("a", "a");
        var old = Directory.CreateDirectory(Path.Combine(Cache, "old")).FullName;
        var file = Path.Combine(old, "old.dll");
        File.WriteAllText(file, "");

        if (OperatingSystem.IsWindows())
        {
            using (File.OpenRead(file))
                Start();
        }
        else
        {
            Assume.That(Environment.UserName, Is.Not.EqualTo("root"), "root may delete anything");
            File.SetUnixFileMode(old, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                Start();
            }
            finally
            {
                File.SetUnixFileMode(old, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Assert.That(_log.Warnings, Has.One.Contains(old));

        void Start() => Bootstrap(typeof(Scotland2.BepInEx.IL2CPP.NativeModPlugin), _ => { });
    }
}
