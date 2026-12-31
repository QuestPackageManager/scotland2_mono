using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scotland2.Mono.Loader;

/// <summary>
/// A native library file that has not been loaded yet.
/// </summary>
public sealed class NativeBinary
{
    private readonly string? _linkName;

    public NativeBinary(string filePath, BinaryDependencies dependencies)
    {
        FilePath = Path.GetFullPath(filePath);
        Dependencies = dependencies.Libraries;
        _linkName = dependencies.LinkName;
    }

    public string FilePath { get; }

    /// <summary>File name including the extension.</summary>
    public string Name => Path.GetFileName(FilePath);

    /// <summary>File names of the libraries this one links to directly.</summary>
    public IReadOnlyList<string> Dependencies { get; }

    /// <summary>Whether this library links to <paramref name="other"/>.</summary>
    public bool DependsOn(NativeBinary other) => Dependencies.Any(other.IsLinkedAs);

    private bool IsLinkedAs(string dependency) =>
        string.Equals(dependency, Name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(dependency, _linkName, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Name;
}
