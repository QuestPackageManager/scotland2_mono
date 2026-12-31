using System;
using System.Collections.Generic;

namespace Scotland2.Mono.Loader;

/// <summary>Reads what a native library links to, without loading it.</summary>
public interface IDependencyReader
{
    /// <exception cref="BadImageFormatException">The file is not a readable native library.</exception>
    BinaryDependencies Read(string path);
}

public sealed class BinaryDependencies
{
    public BinaryDependencies(IReadOnlyList<string> libraries, string? linkName = null)
    {
        Libraries = libraries;
        LinkName = linkName;
    }

    public static BinaryDependencies None { get; } = new([]);

    /// <summary>File names of the libraries this one links to directly.</summary>
    public IReadOnlyList<string> Libraries { get; }

    /// <summary>
    /// The name others link to this library by, when the file says so (ELF SONAME, Mach-O install name). It can differ from
    /// the file name.
    /// </summary>
    public string? LinkName { get; }
}
