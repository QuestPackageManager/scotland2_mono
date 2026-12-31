using System.IO;
using NUnit.Framework;
using Scotland2.Mono.Tests.Support;

namespace Scotland2.Mono.Tests;

[TestFixture]
public class ModloaderHostTests
{
    [TestCase("GameAssembly")]
    [TestCase("UnityPlayer")]
    public void GameLibraries_AreFoundWhereUnityPutsThem(string library)
    {
        using var game = new TempDirectory();
        var platform = new FakePlatform();
#if GAME_MACOS
        platform.Add(Path.Combine(game.Path, "Game.app", "Contents", "Frameworks"), library);
#else
        platform.Add(game.Path, library);
#endif

        _ = new ModloaderHost(new TestLog(), game.Path, game.Path, "test", platform, platform);

        Assert.That(platform.Loaded, Is.EqualTo(new[] { library + platform.LibraryExtension }));
    }
}
