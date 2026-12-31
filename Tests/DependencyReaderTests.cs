using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Scotland2.Mono.Loader;
using Scotland2.Mono.Tests.Support;

namespace Scotland2.Mono.Tests;

/// <summary>Reads libraries of the platform the tests are built for.</summary>
[TestFixture]
public class DependencyReaderTests
{
    private readonly BinaryDependencyReader _reader = new();

    [Test]
    public void Read_FindsDirectDependencies()
    {
        var dependencies = _reader.Read(NativeFixtures.PathOf("a_dependent"));

        Assert.That(dependencies.Libraries, Does.Contain("z_dependency" + NativeFixtures.Extension));
#if GAME_WINDOWS
        Assert.That(dependencies.LinkName, Is.Null);
#else
        Assert.That(dependencies.LinkName, Is.EqualTo("a_dependent" + NativeFixtures.Extension));
#endif
    }

    [Test]
    public void Read_TruncatedFile_NeverThrowsAnythingElse()
    {
        var content = File.ReadAllBytes(NativeFixtures.PathOf("a_dependent"));
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "file");

        foreach (var length in Enumerable.Range(0, 64).Select(i => i * content.Length / 64))
        {
            File.WriteAllBytes(path, content.Take(length).ToArray());
            ReadExpectingOnlyBadImage(path);
        }
    }

    [Test]
    public void Read_CorruptFile_NeverThrowsAnythingElse()
    {
        var original = File.ReadAllBytes(NativeFixtures.PathOf("a_dependent"));
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "file");
        var random = new Random(1234);

        for (var round = 0; round < 200; round++)
        {
            var content = (byte[])original.Clone();
            for (var i = 0; i < 8; i++)
                content[random.Next(4, Math.Min(1024, content.Length))] = (byte)random.Next(256);

            File.WriteAllBytes(path, content);
            ReadExpectingOnlyBadImage(path);
        }
    }

    [TestCase("")]
    [TestCase("this is not a library")]
    public void Read_OtherFile_Throws(string content)
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "file.dll");
        File.WriteAllText(path, content);

        Assert.That(() => _reader.Read(path), Throws.TypeOf<BadImageFormatException>());
    }

    private void ReadExpectingOnlyBadImage(string path)
    {
        try
        {
            _reader.Read(path);
        }
        catch (BadImageFormatException)
        {
            // Expected for most damage.
        }
    }

#if GAME_LINUX
    [Test]
    public void Read_ElfWithoutSections_ThrowsInsteadOfReportingNoDependencies()
    {
        using var directory = new TempDirectory();
        var content = File.ReadAllBytes(NativeFixtures.PathOf("a_dependent"));
        Array.Clear(content, 0x28, 8); // e_shoff
        Array.Clear(content, 0x3C, 4); // e_shnum, e_shstrndx
        var path = Path.Combine(directory.Path, "file.so");
        File.WriteAllBytes(path, content);

        Assert.That(() => _reader.Read(path), Throws.TypeOf<BadImageFormatException>());
    }
#endif
}
