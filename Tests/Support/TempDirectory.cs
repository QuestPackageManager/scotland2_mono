using System;
using System.IO;

namespace Scotland2.Mono.Tests.Support;

internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } =
        Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Scotland2Tests_" + Guid.NewGuid()))
            .FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (UnauthorizedAccessException ex) when (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            // Windows does not delete assemblies that are loaded, and tests that load them cannot unload them.
            NUnit.Framework.TestContext.Out.WriteLine($"Left behind {Path}: {ex.Message}");
        }
    }
}
