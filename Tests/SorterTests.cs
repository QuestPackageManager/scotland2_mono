using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Scotland2.Mono.Loader;

namespace Scotland2.Mono.Tests;

[TestFixture]
public class SorterTests
{
    [Test]
    public void DependenciesComeFirst()
    {
        var sorted = Sort(out var unordered, Binary("a.dll", "b.dll"), Binary("b.dll", "c.dll"), Binary("c.dll"));

        Assert.That(sorted, Is.EqualTo(new[] { "c.dll", "b.dll", "a.dll" }));
        Assert.That(unordered, Is.Empty);
    }

    [Test]
    public void IndependentLibraries_KeepTheirOrder() =>
        Assert.That(Sort(out _, Binary("b.dll"), Binary("a.dll"), Binary("c.dll")),
            Is.EqualTo(new[] { "b.dll", "a.dll", "c.dll" }));

    [Test]
    public void DependencyNames_IgnoreCase() =>
        Assert.That(Sort(out _, Binary("a.dll", "LIB.DLL"), Binary("lib.dll")), Is.EqualTo(new[] { "lib.dll", "a.dll" }));

    [Test]
    public void DependencyNames_MatchTheLinkName()
    {
        var library = new NativeBinary("libfoo.so", new BinaryDependencies([], "libfoo.so.1"));

        Assert.That(Sort(out _, Binary("a.so", "libfoo.so.1"), library), Is.EqualTo(new[] { "libfoo.so", "a.so" }));
    }

    [Test]
    public void DependenciesOutsideTheSet_AreIgnored()
    {
        Assert.That(Sort(out var unordered, Binary("a.dll", "KERNEL32.dll")), Is.EqualTo(new[] { "a.dll" }));
        Assert.That(unordered, Is.Empty);
    }

    [Test]
    public void SelfDependency_IsNotACycle()
    {
        Sort(out var unordered, Binary("a.dll", "a.dll"));
        Assert.That(unordered, Is.Empty);
    }

    [Test]
    public void Cycle_IsReportedAndKeptLast()
    {
        var sorted = Sort(out var unordered, Binary("a.dll", "b.dll"), Binary("b.dll", "a.dll"), Binary("c.dll"));

        Assert.That(sorted, Is.EqualTo(new[] { "c.dll", "a.dll", "b.dll" }));
        Assert.That(unordered, Is.EqualTo(new[] { "a.dll", "b.dll" }));
    }

    [Test]
    public void EmptyInput_GivesEmptyOutput() => Assert.That(Sort(out _), Is.Empty);

    private static NativeBinary Binary(string name, params string[] dependencies) =>
        new(name, new BinaryDependencies(dependencies));

    private static string[] Sort(out string[] unordered, params NativeBinary[] binaries)
    {
        var sorted = TopologicalPluginSorter.Sort(binaries, out var cyclic);
        unordered = cyclic.Select(binary => binary.Name).ToArray();
        return sorted.Select(binary => binary.Name).ToArray();
    }
}
