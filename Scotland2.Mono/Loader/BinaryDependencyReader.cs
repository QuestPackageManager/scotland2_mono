using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if GAME_WINDOWS
using AsmResolver.PE;
#elif GAME_LINUX
using ELFSharp.ELF;
using ELFSharp.ELF.Sections;
#elif GAME_MACOS
using ELFSharp.MachO;
#endif
// ReSharper disable UseUtf8StringLiteral

namespace Scotland2.Mono.Loader;

/// <summary>
/// Reads libraries of the platform this build is for: PE on Windows, ELF on Linux and Mach-O on macOS.
/// </summary>
public sealed class BinaryDependencyReader : IDependencyReader
{
    // The first bytes of the format.
#if GAME_WINDOWS
    private const string Format = "PE";
    private static ReadOnlySpan<byte> PeMagic => "MZ"u8;
#elif GAME_LINUX
    private const string Format = "ELF";
    private const string ElfStringTable = ".dynstr";
    private static ReadOnlySpan<byte> ElfMagic => [0x7F, (byte)'E', (byte)'L', (byte)'F'];
#elif GAME_MACOS
    private const string Format = "Mach-O";
    private static ReadOnlySpan<byte> MachO64Magic => [0xCF, 0xFA, 0xED, 0xFE];
    private static ReadOnlySpan<byte> MachOUniversalMagic => [0xCA, 0xFE, 0xBA, 0xBE];
#endif

    public BinaryDependencies Read(string path)
    {
        try
        {
            // Read up front: the parsers map or hold the file open, which would stop mods being replaced on Windows.
            var content = File.ReadAllBytes(path);
            ReadOnlySpan<byte> start = content;

#if GAME_WINDOWS
            if (start.StartsWith(PeMagic))
                return ReadPe(content);
#elif GAME_LINUX
            if (start.StartsWith(ElfMagic))
                return ReadElf(content);
#elif GAME_MACOS
            if (start.StartsWith(MachO64Magic) || start.StartsWith(MachOUniversalMagic))
                return ReadMachO(content);
#endif
        }
        // The parsers throw many different types on malformed input, and one bad file must not stop the others.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new BadImageFormatException($"Cannot read {Path.GetFileName(path)}: {ex.Message}", ex);
        }

        throw new BadImageFormatException($"{Path.GetFileName(path)} is not a {Format} file");
    }

#if GAME_WINDOWS
    /// <summary>Reads the import table of a Windows DLL. Delay-loaded imports are not included.</summary>
    private static BinaryDependencies ReadPe(byte[] content)
    {
        var image = PEImage.FromBytes(content);
        return new BinaryDependencies(FileNames(image.Imports.Select(module => module.Name)));
    }
#elif GAME_LINUX
    /// <summary>Reads the NEEDED and SONAME entries of a Linux library.</summary>
    /// <exception cref="BadImageFormatException">It is not 64-bit, or has no readable dependency table.</exception>
    private static BinaryDependencies ReadElf(byte[] content)
    {
        using var elf = ELFReader.Load(new MemoryStream(content), true);
        if (elf is not ELF<ulong> elf64)
            throw new BadImageFormatException("only 64-bit libraries are supported");

        var dynamic = elf64.GetSections<DynamicSection<ulong>>().FirstOrDefault();
        if (dynamic is null || !elf64.TryGetSection(ElfStringTable, out var section) ||
            section is not IStringTable names)
            throw new BadImageFormatException("it has no readable dependency table");

        IEnumerable<string> NamesOf(DynamicTag tag) =>
            dynamic.Entries.Where(entry => entry.Tag == tag).Select(entry => names[(long)entry.Value]);

        return new BinaryDependencies(FileNames(NamesOf(DynamicTag.Needed)), NamesOf(DynamicTag.SoName).FirstOrDefault());
    }
#elif GAME_MACOS
    /// <summary>Reads the linked libraries and install name of a macOS library, for all its architectures.</summary>
    private static BinaryDependencies ReadMachO(byte[] content)
    {
        // A universal binary holds one image per architecture. They normally agree, so the union is safe for ordering.
        IReadOnlyList<MachO> images = MachOReader.LoadFat(new MemoryStream(content), true);

        var libraries = images.SelectMany(image => image.GetCommandsOfType<LoadDylib>().Select(dylib => dylib.Name)
            .Concat(image.GetCommandsOfType<LoadWeakDylib>().Select(dylib => dylib.Name))
            .Concat(image.GetCommandsOfType<ReexportDylib>().Select(dylib => dylib.Name)));
        var installName = images.SelectMany(image => image.GetCommandsOfType<IdDylib>())
            .Select(dylib => dylib.Name).FirstOrDefault();

        return new BinaryDependencies(FileNames(libraries), installName is null ? null : FileName(installName));
    }
#endif

    /// <summary>
    /// Turns the library names stored in a binary into file names to match against other mods. Drops empty names and
    /// duplicates, ignoring case. Universal Mach-O files repeat each name for every architecture.
    /// </summary>
    private static List<string> FileNames(IEnumerable<string?> names) =>
        names.Where(name => !string.IsNullOrEmpty(name)).Select(name => FileName(name!))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Removes the folder from a library name, such as <c>@rpath/libfoo.dylib</c>. Import tables rarely have one on
    /// Windows and Linux, but install names on macOS always do.
    /// </summary>
    private static string FileName(string name) => Path.GetFileName(name);
}
